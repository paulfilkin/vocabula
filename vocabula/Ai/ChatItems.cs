using System.Text.Json;
using System.Text.Json.Nodes;
using Vocabula.Resources;

namespace Vocabula.Ai;

/// <summary>
/// One line of the Assistant pane.  <see cref="Changed"/> fires when a running item moves on (a tool finishing, an
/// approval answered, a streamed reply growing); the pane draws it again.  No WPF here, so the tests compile it in.
/// </summary>
public abstract class ChatItem
{
    // Set when an item is restored from a saved conversation.
    public DateTime Time { get; init; } = DateTime.Now;

    public event Action? Changed;

    protected void RaiseChanged() => Changed?.Invoke();

    internal static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    internal static string Format(JsonObject arguments) => arguments.ToJsonString(Indented);
}

public sealed class UserMessage(string text, string context) : ChatItem
{
    public string Text { get; } = text;

    /// <summary>Where the person was when they asked ("Medical · English to German"), shown under the message.</summary>
    public string Context { get; } = context;

    public override string ToString() => Text;
}

public sealed class AssistantMessage(string text) : ChatItem
{
    private string _text = text;

    /// <summary>Grows while a streamed reply (Ollama) is written.</summary>
    public string Text { get => _text; set { _text = value; RaiseChanged(); } }

    public override string ToString() => Text;
}

public sealed class NoticeMessage(string text, bool isError) : ChatItem
{
    public string Text { get; } = text;
    public bool IsError { get; } = isError;

    public override string ToString() => Text;
}

public enum ToolActivityState
{
    Running,
    Done,
    Failed,
    Declined,
}

/// <summary>A tool the Assistant used: what it was, its arguments, and what came back.</summary>
public sealed class ToolActivity : ChatItem
{
    private ToolActivityState _state = ToolActivityState.Running;
    private string _summary = Strings.Asst_Running;
    private string _result = string.Empty;

    /// <param name="program">The other program that called it through the MCP server, or null for the Assistant.</param>
    public ToolActivity(AssistantTool tool, JsonObject arguments, string? program = null)
        : this(tool.Title(), Format(arguments), program)
    {
    }

    /// <summary>A tool activity as saved (a restored conversation).</summary>
    public ToolActivity(string title, string arguments, string? program = null)
    {
        Title = title;
        Arguments = arguments;
        Program = program;
    }

    public string Title { get; }
    public string Arguments { get; }
    public string? Program { get; }

    public ToolActivityState State { get => _state; set { _state = value; RaiseChanged(); } }
    public string Summary { get => _summary; set { _summary = value; RaiseChanged(); } }
    public string Result { get => _result; set { _result = value; RaiseChanged(); } }

    public override string ToString() => $"{Title}: {Summary}";
}

/// <summary>
/// The end of a request that changed termbases: each change in a line, and Revert, which puts them back, last first,
/// while nothing else has changed those entries since.  A line restored from a saved conversation can't revert.
/// </summary>
public sealed class ChangesMade(IReadOnlyList<string> lines, Func<string?>? revert, string? outcome = null) : ChatItem
{
    private Func<string?>? _revert = revert;

    public IReadOnlyList<string> Lines { get; } = lines;
    public string? Outcome { get; private set; } = outcome;
    public bool CanRevert => _revert is not null && Outcome is null;

    /// <summary>Puts the changes back; the outcome says it was done, or why not.</summary>
    public void Revert()
    {
        if (_revert is null || Outcome is not null) return;
        var problem = _revert();
        Outcome = problem is null ? Strings.Asst_Reverted : string.Format(Strings.Asst_RevertFailed, problem);
        _revert = null;
        RaiseChanged();
    }

    public override string ToString() => string.Join("\n", Lines);
}

/// <summary>One hit in a list the pane draws (a search's): the termbase, the entry, its term and how it matched.</summary>
public sealed record EntryRow(string TermbaseId, string Termbase, int Entry, string Term, string Detail);

/// <summary>
/// Entries a tool found, drawn by vocabula under its step (every one, not only those the model is given), each with
/// Open, which shows it in the Terms panel.  The model gets a short summary, so the list is complete and quick with any
/// model (LLM_Assistant_Approach 5).
/// </summary>
public sealed class EntryList(string heading, IReadOnlyList<EntryRow> rows) : ChatItem
{
    /// <summary>Rows shown before Show all is pressed.</summary>
    public const int FirstShown = 10;

    public string Heading { get; } = heading;
    public IReadOnlyList<EntryRow> Rows { get; } = rows;

    /// <summary>Shows a row's entry; set by the session, so a restored list works too.</summary>
    public Action<EntryRow>? Open { get; set; }

    private bool _showAll;
    public bool ShowAll { get => _showAll; set { _showAll = value; RaiseChanged(); } }

    public IEnumerable<EntryRow> Shown => ShowAll ? Rows : Rows.Take(FirstShown);

    public bool HasMore => !ShowAll && Rows.Count > FirstShown;

    public string ToSaved() => JsonSerializer.Serialize(Rows);

    public static EntryList FromSaved(string heading, string? rows, DateTime time)
    {
        List<EntryRow>? list = null;
        try { list = JsonSerializer.Deserialize<List<EntryRow>>(rows ?? "[]"); }
        catch (JsonException) { }
        return new EntryList(heading, list ?? []) { Time = time };
    }

    public override string ToString() => Heading;
}

/// <summary>
/// What an MCP server marked in a tool's answer as meant for the person (#139), under its step in the server's own words,
/// with the server's name.  A long one shows its beginning until Show all is pressed.
/// </summary>
public sealed class ServerMessage(string server, IReadOnlyList<string> parts) : ChatItem
{
    /// <summary>The most lines and characters shown before Show all is pressed: high, so a caveat at the end is seldom hidden.</summary>
    public const int FirstLines = 50;
    public const int FirstLength = 5000;

    /// <summary>The server's name as the person has it in Settings, not the one it gives itself.</summary>
    public string Server { get; } = server;

    /// <summary>The marked parts, each as the server sent it.</summary>
    public IReadOnlyList<string> Parts { get; } = parts;

    private readonly IReadOnlyList<string> _beginning = Beginning(parts);

    private bool _showAll;
    public bool ShowAll { get => _showAll; set { _showAll = value; RaiseChanged(); } }

    public IReadOnlyList<string> Shown => ShowAll ? Parts : _beginning;

    public bool HasMore => !ShowAll && _beginning.Sum(p => p.Length) < Parts.Sum(p => p.Length);

    /// <summary>The first lines of the parts, whole lines only unless the very first is too long by itself.</summary>
    private static List<string> Beginning(IReadOnlyList<string> parts)
    {
        var shown = new List<string>();
        int lines = 0, length = 0;
        foreach (var part in parts)
        {
            var end = 0;
            while (end < part.Length)
            {
                var newLine = part.IndexOf('\n', end);
                var next = newLine < 0 ? part.Length : newLine + 1;
                if (lines == FirstLines || length + next - end > FirstLength)
                {
                    if (lines == 0) end = char.IsHighSurrogate(part[FirstLength - 1]) ? FirstLength - 1 : FirstLength;
                    if (end > 0) shown.Add(part[..end]);
                    return shown;
                }
                length += next - end;
                lines++;
                end = next;
            }
            shown.Add(part);
        }
        return shown;
    }

    public override string ToString() => string.Join("\n\n", Parts);
}

/// <summary>The Assistant, or another program, wants to use a tool that asks first: the person allows it once, always, or declines.</summary>
public sealed class ApprovalRequest : ChatItem
{
    private readonly TaskCompletionSource<(bool Allowed, bool Always)> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _ended;

    /// <param name="program">The other program asking, through the MCP server ("Claude Desktop"), or null for the Assistant.</param>
    public ApprovalRequest(AssistantTool tool, JsonObject arguments, string? program = null)
        : this(tool.Title(), tool.Describe?.Invoke(arguments) ?? string.Format(Strings.Asst_UseTool, tool.Title()), Format(arguments), program)
    {
        CanAlwaysAllow = !tool.AlwaysAsks && tool.Costs is null;
    }

    private ApprovalRequest(string title, string description, string arguments, string? program)
    {
        Title = title;
        Description = description;
        Arguments = arguments;
        Program = program;
    }

    /// <summary>A card still waiting, with its sentence given (the sample exchange in check pictures).</summary>
    public static ApprovalRequest Sample(AssistantTool tool, string description, JsonObject arguments) =>
        new(tool.Title(), description, Format(arguments), null) { CanAlwaysAllow = !tool.AlwaysAsks && tool.Costs is null };

    /// <summary>An approval as saved (a restored conversation): already answered, with its outcome.</summary>
    public static ApprovalRequest Restored(string title, string description, string arguments, string outcome, string? program)
    {
        var approval = new ApprovalRequest(title, description, arguments, program);
        approval.End(false, false, outcome);
        return approval;
    }

    public string Title { get; }
    public string Description { get; }
    public string Arguments { get; }

    /// <summary>The other program asking, or null for the Assistant itself.</summary>
    public string? Program { get; }

    /// <summary>False for tools that ask every time (deleting and merging entries).</summary>
    public bool CanAlwaysAllow { get; private init; }

    public bool IsPending => !_answer.Task.IsCompleted;

    public string Outcome { get; private set; } = string.Empty;

    public Task<(bool Allowed, bool Always)> Answered => _answer.Task;

    /// <summary>The card went without the person's answer: the program stopped waiting, or the time was up.</summary>
    public bool Withdrawn { get; private set; }

    public void Answer(bool allowed, bool always) =>
        End(allowed, always, !allowed ? Strings.Asst_Declined : always ? Strings.Asst_AllowedAlways : Strings.Asst_Allowed);

    /// <summary>Ends the card as not allowed, with the reason shown on it; nothing if it was answered already.</summary>
    public void Withdraw(string reason) => End(false, false, reason, withdrawn: true);

    /// <summary>The first end counts, from whichever thread.  The outcome is set before those waiting go on.</summary>
    private void End(bool allowed, bool always, string outcome, bool withdrawn = false)
    {
        if (Interlocked.Exchange(ref _ended, 1) != 0) return;
        Withdrawn = withdrawn;
        Outcome = outcome;
        _answer.SetResult((allowed, always));
        RaiseChanged();
    }

    public override string ToString() => Description;
}
