using System.Text.Json.Nodes;
using Vocabula.Ai;

namespace Vocabula.Tests;

/// <summary>
/// The Assistant's request loop (TDD 12, #18), with a scripted model in place of a service (HoboLibris's pattern): replies,
/// approvals, declined and refused calls, Stop, empty replies, the step limit, what the changes were and Revert, the
/// context on the message or in the prompt, a request whose start stays the same for the cache, and the conversation
/// kept between sessions.  No network, no key sent anywhere.
/// </summary>
public sealed class AssistantTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public AssistantTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>A model that gives the replies queued, in order, and records what each request sent.</summary>
    private sealed class ScriptedModel : IChatProvider
    {
        public Queue<Func<ChatReply>> Replies { get; } = new();
        public List<(string System, List<ChatTurn> Turns, List<ToolSpec> Tools)> Sent { get; } = [];

        public Task<ChatReply> CompleteAsync(string system, IReadOnlyList<ChatTurn> turns, IReadOnlyList<ToolSpec> tools, CancellationToken cancel, Action<string>? onText = null)
        {
            Sent.Add((system, turns.ToList(), tools.ToList()));
            return Task.FromResult(Replies.Count > 0 ? Replies.Dequeue()() : Text("(no more replies)"));
        }

        public void Say(string text) => Replies.Enqueue(() => Text(text));

        public void Call(string tool, JsonObject? args = null) =>
            Replies.Enqueue(() => new ChatReply("", [new ToolCall("call-" + Guid.NewGuid().ToString("N")[..6], tool, args ?? [])], "tool_use", 10, 5));

        private static ChatReply Text(string text) => new(text, [], "end_turn", 10, 5);
    }

    /// <summary>The host: settings, tools that read and change a list of words, and the context.</summary>
    private sealed class Host : IAssistantHost
    {
        public AssistantSettings Settings { get; } = new();
        public List<string> Words { get; } = ["apple"];
        public string Screen { get; set; } = "Termbases";
        public List<AssistantTool> ToolList { get; } = [];
        public int Saves;

        public Host()
        {
            Settings.SetApiKey(ModelProvider.Anthropic, "test-key");
            ToolList.Add(new AssistantTool
            {
                Name = "list_words", Title = () => "List words", Description = "The words.", Schema = Schema.Object(),
                Run = (_, _) => Task.FromResult(new ToolOutcome(string.Join(",", Words))),
            });
            ToolList.Add(new AssistantTool
            {
                Name = "add_word", Title = () => "Add a word", Description = "Adds a word.", Changes = true, Group = ToolGroups.Editing,
                Schema = Schema.Object(("word", Schema.String(null), true)),
                Check = args => args.Str("word") is null ? new ToolOutcome("Give word.", true) : null,
                Describe = args => "Add " + args.Str("word"),
                Run = (args, _) =>
                {
                    var word = args.Str("word")!;
                    Words.Add(word);
                    return Task.FromResult(new ToolOutcome("added", Summary: "Added") { Changed = "Added " + word, Undo = () => { Words.Remove(word); return null; } });
                },
            });
            ToolList.Add(new AssistantTool
            {
                Name = "delete_all", Title = () => "Delete all", Description = "Deletes every word.", Changes = true, AlwaysAsks = true, Group = ToolGroups.Checking,
                Schema = Schema.Object(),
                Run = (_, _) => { Words.Clear(); return Task.FromResult(new ToolOutcome("deleted") { Changed = "Deleted all" }); },
            });
        }

        public IReadOnlyList<AssistantTool> Tools => ToolList;
        public void SaveSettings() => Saves++;
        public JsonObject Context() => new() { ["workspace"] = Screen, ["interface_language"] = "en" };
        public string ContextLine() => Screen;
        public void OpenEntry(EntryRow row) { }
    }

    private static (AssistantSession Session, Host Host, ScriptedModel Model) Make(string? conversation = null, Action<Host>? setUp = null)
    {
        var host = new Host();
        setUp?.Invoke(host);
        var model = new ScriptedModel();
        var session = new AssistantSession(host, conversation) { ProviderFactory = _ => model, Prepare = _ => Task.FromResult<string?>(null) };
        return (session, host, model);
    }

    /// <summary>Answers the next approval card that appears, as the person would.</summary>
    private static void AnswerCards(AssistantSession session, bool allow, bool always = false) =>
        session.Items.CollectionChanged += (_, e) =>
        {
            foreach (var item in e.NewItems?.OfType<ApprovalRequest>() ?? []) item.Answer(allow, always);
        };

    [Fact]
    public async Task A_reply_without_tools_ends_the_request()
    {
        var (session, _, model) = Make();
        model.Say("Hello.");
        await session.SendAsync("Hi");
        Assert.Equal("Hello.", Assert.Single(session.Items.OfType<AssistantMessage>()).Text);
        Assert.Single(model.Sent);
        Assert.False(session.IsBusy);
    }

    [Fact]
    public async Task The_conversation_adds_up_its_tokens_and_cost_and_keeps_them()
    {
        var path = Path.Combine(_folder, "conversation.bin");
        void Priced(Host host)
        {
            host.Settings.Prices[AssistantSettings.PriceKey(host.Settings.Provider, host.Settings.Model)] = new ModelPrice { Input = 3, Output = 15 };
            host.Settings.Currency = "GBP";
        }
        var (session, _, model) = Make(path, Priced);
        Assert.Equal("", session.SpentLine);
        model.Say("One.");
        await session.SendAsync("Hi");
        model.Say("Two.");
        await session.SendAsync("Again");
        // Each scripted reply is 10 tokens in and 5 out: 10 × 3 + 5 × 15 per million, twice.
        Assert.Equal(new TokenUsage(20, 0, 0, 10), session.Spent.Usage);
        Assert.Equal(2 * (10 * 3m + 5 * 15m) / 1_000_000m, session.Spent.Cost);
        Assert.Contains("GBP", session.SpentLine);

        var (reopened, _, _) = Make(path, Priced);
        Assert.Equal(session.Spent.Cost, reopened.Spent.Cost);
        Assert.Equal(session.Spent.Usage, reopened.Spent.Usage);
        reopened.ClearConversation();
        Assert.True(reopened.Spent.Usage.IsEmpty);
        Assert.Equal("", reopened.SpentLine);

        // Without a price, the tokens and that the model has none (#28).
        var (unpriced, unpricedHost, unpricedModel) = Make();
        unpricedModel.Say("Three.");
        await unpriced.SendAsync("Hi");
        Assert.False(unpriced.Spent.Priced);
        Assert.True(unpriced.Spent.Unpriced);
        Assert.True(unpriced.PriceMissing);
        Assert.Contains(string.Format(Vocabula.Resources.Strings.Cost_NoPrice, unpricedHost.Settings.Model), unpriced.SpentLine);
    }

    [Fact]
    public async Task A_change_asks_first_and_ends_with_what_changed_and_revert()
    {
        var (session, host, model) = Make();
        AnswerCards(session, allow: true);
        model.Call("add_word", new JsonObject { ["word"] = "pear" });
        model.Say("Added pear.");
        await session.SendAsync("Add pear");
        Assert.Equal(["apple", "pear"], host.Words);
        var changes = Assert.Single(session.Items.OfType<ChangesMade>());
        Assert.Equal(["Added pear"], changes.Lines);
        Assert.True(changes.CanRevert);
        changes.Revert();
        Assert.Equal(["apple"], host.Words);
        Assert.False(changes.CanRevert);
    }

    [Fact]
    public async Task A_declined_call_says_nothing_was_done()
    {
        var (session, host, model) = Make();
        AnswerCards(session, allow: false);
        model.Call("add_word", new JsonObject { ["word"] = "pear" });
        model.Say("I couldn't add it.");
        await session.SendAsync("Add pear");
        Assert.Equal(["apple"], host.Words);
        var result = model.Sent[1].Turns.OfType<ToolResultsTurn>().Last().Results.Single();
        Assert.Equal(AssistantSession.DeclinedResult, result.Content);
        Assert.Empty(session.Items.OfType<ChangesMade>());
    }

    [Fact]
    public async Task Always_allow_saves_the_policy_but_a_tool_that_always_asks_keeps_asking()
    {
        var (session, host, model) = Make();
        AnswerCards(session, allow: true, always: true);
        model.Call("add_word", new JsonObject { ["word"] = "pear" });
        model.Call("delete_all");
        model.Say("Done.");
        await session.SendAsync("Go");
        Assert.Equal(ToolPolicy.Allow, host.Settings.ToolPolicies["add_word"]);
        Assert.False(host.Settings.ToolPolicies.ContainsKey("delete_all"));
        Assert.All(session.Items.OfType<ApprovalRequest>().Where(a => a.Title == "Delete all"), a => Assert.False(a.CanAlwaysAllow));
        Assert.Equal(1, host.Saves);
    }

    [Fact]
    public async Task A_call_that_can_do_nothing_is_answered_without_a_card()
    {
        var (session, _, model) = Make();
        model.Call("add_word");
        model.Say("Which word?");
        await session.SendAsync("Add a word");
        Assert.Empty(session.Items.OfType<ApprovalRequest>());
        Assert.Equal("Give word.", model.Sent[1].Turns.OfType<ToolResultsTurn>().Last().Results.Single().Content);
    }

    [Fact]
    public async Task Stop_while_a_card_waits_answers_the_open_call()
    {
        var (session, host, model) = Make();
        session.Items.CollectionChanged += (_, e) =>
        {
            if (e.NewItems?.OfType<ApprovalRequest>().Any() == true) session.Stop();
        };
        model.Call("add_word", new JsonObject { ["word"] = "pear" });
        await session.SendAsync("Add pear");
        Assert.Equal(["apple"], host.Words);
        // Every tool call has its result, so the next request is accepted by the services.
        var turns = session.Turns.ToList();
        var at = turns.FindIndex(t => t is AssistantTurn { ToolCalls.Count: > 0 });
        var calls = (AssistantTurn)turns[at];
        var results = Assert.IsType<ToolResultsTurn>(turns[at + 1]);
        Assert.Equal(calls.ToolCalls.Select(c => c.Id), results.Results.Select(r => r.CallId));
    }

    [Fact]
    public async Task An_empty_reply_is_said_and_not_kept()
    {
        var (session, _, model) = Make();
        model.Replies.Enqueue(() => new ChatReply("", [], "end_turn", 10, 0));
        await session.SendAsync("Hi");
        Assert.Single(session.Items.OfType<NoticeMessage>());
        Assert.DoesNotContain(session.Turns, t => t is AssistantTurn);
    }

    [Fact]
    public async Task The_step_limit_stops_a_request()
    {
        var (session, _, model) = Make(setUp: h => h.Settings.MaxSteps = 2);
        model.Call("list_words");
        model.Call("list_words");
        model.Call("list_words");
        await session.SendAsync("Loop");
        Assert.Equal(2, model.Sent.Count);
        Assert.NotEmpty(session.Items.OfType<NoticeMessage>());
    }

    [Fact]
    public async Task No_key_means_nothing_is_sent()
    {
        var (session, _, model) = Make(setUp: h => h.Settings.SetApiKey(ModelProvider.Anthropic, null));
        await session.SendAsync("Hi");
        Assert.Empty(model.Sent);
        Assert.True(Assert.Single(session.Items.OfType<NoticeMessage>()).IsError);
    }

    [Fact]
    public async Task A_hosted_model_gets_the_context_on_the_message_and_a_start_that_stays_the_same()
    {
        var (session, host, model) = Make();
        AnswerCards(session, allow: true);
        model.Call("list_words");
        model.Say("apple");
        await session.SendAsync("Which words?");
        host.Screen = "Extract";
        model.Say("Still apple.");
        await session.SendAsync("And now?");

        // The context is on each message as it was then, never in the system prompt.
        var users = session.Turns.OfType<UserTurn>().ToList();
        Assert.Contains("Termbases", users[0].ForModel);
        Assert.Contains("Extract", users[1].ForModel);
        Assert.All(model.Sent, s => Assert.DoesNotContain("Extract", s.System));

        // Every request starts with the same tools and system prompt, so a service reads them from its cache; and the
        // Anthropic request marks the prompt for an hour and the last message for five minutes.
        var options = host.Settings.ProviderOptions(1000);
        var bodies = model.Sent.Select(s => AnthropicChatProvider.Body(options, s.System, s.Turns, s.Tools)).ToList();
        Assert.All(bodies, b => Assert.Equal(bodies[0]["tools"]!.ToJsonString(), b["tools"]!.ToJsonString()));
        Assert.All(bodies, b => Assert.Equal(bodies[0]["system"]!.ToJsonString(), b["system"]!.ToJsonString()));
        Assert.Equal("1h", (string?)bodies[0]["system"]![0]!["cache_control"]!["ttl"]);
        var lastMessage = (JsonArray)bodies[^1]["messages"]![((JsonArray)bodies[^1]["messages"]!).Count - 1]!["content"]!;
        Assert.NotNull(lastMessage[^1]!["cache_control"]);
        // The earlier messages go again unchanged, apart from the moving cache mark.
        var first = bodies[1]["messages"]!.ToJsonString().Replace(",\"cache_control\":{\"type\":\"ephemeral\"}", "");
        var later = bodies[2]["messages"]!.ToJsonString().Replace(",\"cache_control\":{\"type\":\"ephemeral\"}", "");
        Assert.StartsWith(first.TrimEnd(']'), later);
        // get_context is offered to a hosted model, first.
        Assert.Equal("get_context", model.Sent[0].Tools[0].Name);
    }

    [Fact]
    public async Task A_model_on_this_computer_gets_the_context_in_its_prompt_and_tools_in_groups()
    {
        var (session, _, model) = Make(setUp: h =>
        {
            h.Settings.Provider = ModelProvider.OpenAICompatible;
            h.Settings.Endpoint = "http://localhost:1234/v1";
        });
        model.Call("use_tools", new JsonObject { ["group"] = ToolGroups.Checking });
        model.Say("Ready.");
        await session.SendAsync("Hi");
        Assert.Contains("Termbases", model.Sent[0].System);
        Assert.DoesNotContain("[From vocabula", model.Sent[0].Turns.OfType<UserTurn>().Single().ForModel);
        // Editing at the start, checking after use_tools.
        Assert.DoesNotContain(model.Sent[0].Tools, t => t.Name == "delete_all");
        Assert.Contains(model.Sent[0].Tools, t => t.Name == "add_word");
        Assert.Contains(model.Sent[1].Tools, t => t.Name == "delete_all");
    }

    [Fact]
    public async Task The_conversation_is_kept_between_sessions()
    {
        var path = Path.Combine(_folder, "conversation.json");
        var (session, _, model) = Make(path);
        model.Say("Hello.");
        await session.SendAsync("Hi");
        Assert.True(File.Exists(path));
        Assert.DoesNotContain("Hello.", File.ReadAllText(path));

        var (again, _, _) = Make(path);
        Assert.Equal(session.Items.Count, again.Items.Count);
        Assert.Equal(session.Turns.Count, again.Turns.Count);
        Assert.Equal(((UserTurn)session.Turns[0]).Context, ((UserTurn)again.Turns[0]).Context);
        again.ClearConversation();
        Assert.False(File.Exists(path));
    }

    // ---- What an MCP server marks for the person (#139, TDD 12.9) ----

    /// <summary>A request in which the model calls the stand-in server's tool once, which answers with the content given.</summary>
    private static async Task<(AssistantSession Session, ScriptedModel Model)> CallServerAsync(string? content, bool fails = false, string? conversation = null)
    {
        using var server = new McpClientTests.StandIn { CallContent = content, CallFails = fails };
        var (session, _, model) = Make(conversation);
        await session.Hub.ApplyAsync([new Vocabula.Ai.Mcp.McpServerConfig
        {
            Id = "standin", Name = "Stand-in", Transport = Vocabula.Ai.Mcp.McpTransportKind.Http, Url = server.Url, TimeoutSeconds = 10, DefaultPolicy = ToolPolicy.Allow,
        }], TestContext.Current.CancellationToken);
        model.Call(session.McpTools().Single(t => t.OriginalName == "echo").Name, new JsonObject { ["text"] = "hello" });
        model.Say("Done.");
        await session.SendAsync("Ask the server");
        await session.Hub.DisposeAsync();
        return (session, model);
    }

    private static string SentResult(ScriptedModel model) => model.Sent[1].Turns.OfType<ToolResultsTurn>().Single().Results.Single().Content;

    [Fact]
    public async Task A_part_marked_for_the_person_is_shown_under_its_step_and_the_model_is_told()
    {
        const string marked = "**Short answer**\n- One figure: 70.0%";
        var (session, model) = await CallServerAsync(McpClientTests.MixedContent);
        var shown = Assert.Single(session.Items.OfType<ServerMessage>());
        Assert.Equal("Stand-in", shown.Server);
        Assert.Equal([marked], shown.Parts);
        var step = session.Items.IndexOf(session.Items.OfType<ToolActivity>().Single());
        Assert.Equal(step + 1, session.Items.IndexOf(shown));
        Assert.IsType<AssistantMessage>(session.Items[step + 2]);
        // The model gets the whole answer, after a line naming the marked part.
        var sent = SentResult(model);
        Assert.EndsWith("\n\n" + marked + "\nThe rest", sent);
        Assert.StartsWith("(A note from vocabula", sent);
        Assert.Contains("the part of this answer that begins \"**Short answer**\"", sent);
        Assert.Contains("Don't repeat it", sent);
    }

    [Fact]
    public async Task An_answer_marked_throughout_is_named_as_a_whole()
    {
        var (_, model) = await CallServerAsync("""[{ "type": "text", "text": "All of it", "annotations": { "audience": ["user"] } }]""");
        Assert.Contains("this whole answer", SentResult(model));
    }

    [Fact]
    public async Task Two_marked_parts_are_shown_together_and_both_named_to_the_model()
    {
        var (session, model) = await CallServerAsync("""
            [
              { "type": "text", "text": "First part\n- 70.0%", "annotations": { "audience": ["user"] } },
              { "type": "text", "text": "The rest" },
              { "type": "text", "text": "Second part", "annotations": { "audience": ["user"] } }
            ]
            """);
        Assert.Equal(["First part\n- 70.0%", "Second part"], Assert.Single(session.Items.OfType<ServerMessage>()).Parts);
        var sent = SentResult(model);
        Assert.Contains("the parts of this answer that begin \"First part\" and \"Second part\"", sent);
        Assert.EndsWith("\n\nFirst part\n- 70.0%\nThe rest\nSecond part", sent);
    }

    [Fact]
    public async Task The_note_to_the_model_survives_a_cut()
    {
        var (_, model) = await CallServerAsync(new JsonArray(
            new JsonObject { ["type"] = "text", ["text"] = "Short", ["annotations"] = new JsonObject { ["audience"] = new JsonArray("user") } },
            new JsonObject { ["type"] = "text", ["text"] = new string('x', 50_000) }).ToJsonString());
        var sent = SentResult(model);
        Assert.StartsWith("(A note from vocabula", sent);
        Assert.EndsWith("characters]", sent);
    }

    [Fact]
    public async Task An_unmarked_answer_and_an_error_are_as_before()
    {
        var (session, model) = await CallServerAsync(null);
        Assert.Empty(session.Items.OfType<ServerMessage>());
        Assert.Equal("echo: hello", SentResult(model));

        (session, model) = await CallServerAsync(McpClientTests.MixedContent, fails: true);
        Assert.Empty(session.Items.OfType<ServerMessage>());
        Assert.Equal(ToolActivityState.Failed, session.Items.OfType<ToolActivity>().Single().State);
        Assert.Equal("**Short answer**\n- One figure: 70.0%\nThe rest", SentResult(model));
    }

    [Fact]
    public async Task What_a_server_showed_is_kept_between_sessions_and_copied()
    {
        const string marked = "**Short answer**\n- One figure: 70.0%";
        var path = Path.Combine(_folder, "server.json");
        var (session, _) = await CallServerAsync(McpClientTests.MixedContent, conversation: path);
        var (again, _, _) = Make(path);
        var restored = Assert.Single(again.Items.OfType<ServerMessage>());
        Assert.Equal("Stand-in", restored.Server);
        Assert.Equal([marked], restored.Parts);
        Assert.Equal(session.Items.OfType<ServerMessage>().Single().Time, restored.Time);
        Assert.Contains("Stand-in:\n" + marked + "\n\n", session.ConversationText());
        Assert.Equal(session.ConversationText(), again.ConversationText());
    }

    [Fact]
    public void A_long_server_message_shows_its_beginning_until_Show_all()
    {
        string Lines(int count) => string.Join("\n", Enumerable.Range(1, count).Select(i => "Line " + i));
        var fits = new ServerMessage("S", [Lines(ServerMessage.FirstLines)]);
        Assert.False(fits.HasMore);
        Assert.Equal(fits.Parts, fits.Shown);

        // The lines count over all the parts, and the cut is at the end of a line.
        var parts = new ServerMessage("S", [Lines(40), Lines(40)]);
        Assert.True(parts.HasMore);
        Assert.Equal([Lines(40), Lines(10) + "\n"], parts.Shown);
        parts.ShowAll = true;
        Assert.False(parts.HasMore);
        Assert.Equal(parts.Parts, parts.Shown);

        var wide = new ServerMessage("S", [new string('a', 3000) + "\n" + new string('b', 3000)]);
        Assert.Equal([new string('a', 3000) + "\n"], wide.Shown);
        // One line longer than the limit by itself is cut within it.
        var one = new ServerMessage("S", [new string('a', 6000)]);
        Assert.Equal(ServerMessage.FirstLength, one.Shown.Single().Length);
        Assert.True(one.HasMore);
    }

    [Fact]
    public async Task A_reply_claiming_changes_that_were_not_made_is_flagged()
    {
        var (session, _, model) = Make();
        model.Say("I've added the term to your termbase.");
        await session.SendAsync("Add it");
        Assert.Single(session.Items.OfType<NoticeMessage>());
        Assert.True(AssistantSession.ClaimsChanges("Updated 3 entries."));
        Assert.False(AssistantSession.ClaimsChanges("I can add it if you like."));
    }

    [Fact]
    public async Task A_program_is_asked_about_whatever_the_settings_say()
    {
        var (session, host, _) = Make(setUp: h => h.Settings.SkipApprovals = true);
        AnswerCards(session, allow: false);
        var outcome = await session.RunForProgramAsync(host.ToolList[1], new JsonObject { ["word"] = "pear" }, "Claude Desktop", CancellationToken.None);
        Assert.True(outcome.IsError);
        Assert.Equal(["apple"], host.Words);
        Assert.Equal("Claude Desktop", Assert.Single(session.Items.OfType<ApprovalRequest>()).Program);
    }

    [Fact]
    public async Task A_program_that_stops_waiting_has_its_card_withdrawn()
    {
        var (session, host, _) = Make();
        using var gone = new CancellationTokenSource();
        var call = session.RunForProgramAsync(host.ToolList[1], new JsonObject { ["word"] = "pear" }, "Claude Code", CancellationToken.None, gone.Token);
        var card = Assert.Single(session.Items.OfType<ApprovalRequest>());
        Assert.True(card.IsPending);
        gone.Cancel();
        var outcome = await call;
        Assert.True(outcome.IsError);
        Assert.DoesNotContain("declined", outcome.Content);
        Assert.Equal("Claude Code stopped waiting", card.Outcome);
        Assert.Equal("Claude Code stopped waiting", Assert.Single(session.Items.OfType<ToolActivity>()).Summary);
        // Allow pressed too late does nothing.
        card.Answer(true, false);
        Assert.Equal("Claude Code stopped waiting", card.Outcome);
        Assert.Equal(["apple"], host.Words);
    }

    [Fact]
    public async Task A_program_gone_as_Allow_is_pressed_changes_nothing()
    {
        var (session, host, _) = Make();
        using var gone = new CancellationTokenSource();
        // Allowed first, then gone, before the session goes on.
        session.Items.CollectionChanged += (_, e) =>
        {
            if (e.NewItems?.OfType<ApprovalRequest>().SingleOrDefault() is not { } card) return;
            card.Answer(true, false);
            gone.Cancel();
        };
        var outcome = await session.RunForProgramAsync(host.ToolList[1], new JsonObject { ["word"] = "pear" }, "Claude Code", CancellationToken.None, gone.Token);
        Assert.True(outcome.IsError);
        Assert.Equal(["apple"], host.Words);
    }

    [Fact]
    public async Task An_allowed_tool_runs_to_its_end_when_the_program_goes()
    {
        var (session, host, _) = Make();
        using var gone = new CancellationTokenSource();
        var running = new TaskCompletionSource();
        var finish = new TaskCompletionSource();
        var tool = new AssistantTool
        {
            Name = "slow_change", Title = () => "Slow change", Description = "Takes time.", Changes = true, Schema = Schema.Object(),
            Run = async (_, cancel) =>
            {
                running.SetResult();
                await finish.Task;
                cancel.ThrowIfCancellationRequested();
                host.Words.Add("pear");
                return new ToolOutcome("added") { Changed = "Added pear" };
            },
        };
        AnswerCards(session, allow: true);
        var call = session.RunForProgramAsync(tool, [], "Claude Code", CancellationToken.None, gone.Token);
        await running.Task;
        gone.Cancel();
        finish.SetResult();
        Assert.False((await call).IsError);
        Assert.Equal(["apple", "pear"], host.Words);
        Assert.Single(session.Items.OfType<ChangesMade>());
    }

    [Fact]
    public async Task A_card_nobody_answers_is_not_shown_as_declined()
    {
        var (session, host, _) = Make();
        session.ProgramApprovalWait = TimeSpan.FromMilliseconds(50);
        var outcome = await session.RunForProgramAsync(host.ToolList[1], new JsonObject { ["word"] = "pear" }, "Claude Code", CancellationToken.None);
        Assert.True(outcome.IsError);
        Assert.Contains("in time", outcome.Content);
        Assert.Equal("Not answered in time", Assert.Single(session.Items.OfType<ApprovalRequest>()).Outcome);
        Assert.Equal(["apple"], host.Words);
    }

    [Fact]
    public void Context_fitting_leaves_out_old_results_first()
    {
        var turns = new List<ChatTurn>
        {
            new UserTurn("first"),
            new AssistantTurn("", [new ToolCall("1", "list_words", [])]),
            new ToolResultsTurn([new ToolResult("1", "list_words", new string('x', 3000), false)]),
            new AssistantTurn("done", []),
            new UserTurn("second"),
        };
        var fitted = ContextFit.Fit(turns, 0, 200, out var trimmed);
        Assert.True(trimmed);
        Assert.Equal(ContextFit.LeftOut, ((ToolResultsTurn)fitted[2]).Results[0].Content);
        Assert.Equal("second", ((UserTurn)fitted[^1]).Text);
    }
}
