using System.IO.Pipes;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Vocabula.Ai;
using Vocabula.Ai.Server;

namespace Vocabula.Tests;

/// <summary>
/// Calls that wait for the person, through the MCP server and its relay (TDD 12.6, #160): the answer as a stream or as
/// JSON, progress during the wait, and the three ways a program stops waiting: a cancellation, a closed connection and
/// the end of its session.  Over the loopback address, with a tool that waits until the test lets it go.
/// </summary>
public sealed class McpServerTests : IAsyncDisposable
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    /// <summary>A call waits as an approval card does: until it is allowed, or the program is gone.</summary>
    private sealed class WaitingHost : IMcpServerHost
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Allowed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Withdrawn { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<AssistantTool> Tools() =>
        [
            new AssistantTool
            {
                Name = "add_word", Title = () => "Add a word", Description = "Adds a word.", Changes = true, Schema = Schema.Object(),
                Run = (_, _) => Task.FromResult(new ToolOutcome("added")),
            },
        ];

        public string Instructions() => "Rules.";
        public void Log(string line) { }

        public async Task<ToolOutcome> RunAsync(AssistantTool tool, JsonObject arguments, string client, CancellationToken gone, CancellationToken stop)
        {
            using var _ = gone.Register(() => Withdrawn.TrySetResult());
            Asked.TrySetResult();
            await Task.WhenAny(Allowed.Task, Withdrawn.Task).WaitAsync(stop);
            return Allowed.Task.IsCompleted ? await tool.Run(arguments, stop) : new ToolOutcome("withdrawn", true);
        }
    }

    private readonly WaitingHost _host = new();
    private readonly McpServer _server;
    private readonly HttpClient _http = new();
    private readonly int _port;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public McpServerTests()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        _port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        _server = new McpServer(_host, _port, "secret") { KeepAlive = TimeSpan.FromMilliseconds(100) };
        _server.Start();
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _server.DisposeAsync();
    }

    private Task<HttpResponseMessage> SendAsync(string? body, string? session = null, bool stream = false, HttpMethod? method = null, CancellationToken? cancel = null)
    {
        var request = new HttpRequestMessage(method ?? HttpMethod.Post, $"http://127.0.0.1:{_port}/mcp");
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "secret");
        request.Headers.Accept.ParseAdd(stream ? "application/json, text/event-stream" : "application/json");
        if (session is not null) request.Headers.Add("Mcp-Session-Id", session);
        return _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel ?? Ct);
    }

    private const string Init = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","clientInfo":{"name":"test"}}}""";

    private static string Call(string id = "7", string? token = null) =>
        $$$"""{"jsonrpc":"2.0","id":{{{id}}},"method":"tools/call","params":{"name":"add_word","arguments":{}{{{(token is null ? "" : $",\"_meta\":{{\"progressToken\":{token}}}")}}}}}""";

    private static string Cancel(string id = "7") =>
        $$$"""{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":{{{id}}}}}""";

    private async Task<string> StartAsync()
    {
        using var started = await SendAsync(Init);
        return started.Headers.GetValues("Mcp-Session-Id").Single();
    }

    /// <summary>The next event's JSON, or a comment line as it is; null at the end of the stream.</summary>
    private static async Task<string?> NextAsync(StreamReader reader)
    {
        while (await reader.ReadLineAsync(Ct).AsTask().WaitAsync(Soon, Ct) is { } line)
        {
            if (line.StartsWith("data: ", StringComparison.Ordinal)) return line[6..];
            if (line.StartsWith(':')) return line;
        }
        return null;
    }

    [Fact]
    public async Task A_stream_begins_before_the_answer_and_reports_progress()
    {
        var session = await StartAsync();
        // The headers come back although the call is still waiting.
        using var response = await SendAsync(Call(token: "\"p1\""), session, stream: true).WaitAsync(Soon, Ct);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Ct));
        for (int i = 1; i <= 2; i++)
        {
            var progress = JsonNode.Parse((await NextAsync(reader))!)!;
            Assert.Equal("notifications/progress", (string)progress["method"]!);
            Assert.Equal("p1", (string)progress["params"]!["progressToken"]!);
            Assert.Equal(i, (int)progress["params"]!["progress"]!);
        }
        _host.Allowed.SetResult();
        JsonNode answer;
        do answer = JsonNode.Parse((await NextAsync(reader))!)!;
        while (answer["method"] is not null);
        Assert.Equal(7, (int)answer["id"]!);
        Assert.Equal("added", (string)answer["result"]!["content"]![0]!["text"]!);
        Assert.Null(await NextAsync(reader));

        // The connection goes on serving requests.
        using var ping = await SendAsync("""{"jsonrpc":"2.0","id":8,"method":"ping"}""", session);
        Assert.Equal(HttpStatusCode.OK, ping.StatusCode);
    }

    [Fact]
    public async Task Without_a_progress_token_the_stream_has_comment_lines()
    {
        var session = await StartAsync();
        using var response = await SendAsync(Call(), session, stream: true).WaitAsync(Soon, Ct);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Ct));
        Assert.StartsWith(":", await NextAsync(reader));
        _host.Allowed.SetResult();
    }

    [Fact]
    public async Task A_client_that_takes_only_JSON_gets_one_answer()
    {
        var session = await StartAsync();
        var call = SendAsync(Call(), session);
        await _host.Asked.Task.WaitAsync(Soon, Ct);
        Assert.False(call.IsCompleted);
        _host.Allowed.SetResult();
        using var response = await call.WaitAsync(Soon, Ct);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("added", await response.Content.ReadAsStringAsync(Ct));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_cancellation_withdraws_the_call_and_gets_no_answer(bool stream)
    {
        var session = await StartAsync();
        var call = SendAsync(Call(), session, stream);
        await _host.Asked.Task.WaitAsync(Soon, Ct);
        using var accepted = await SendAsync(Cancel(), session);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        await _host.Withdrawn.Task.WaitAsync(Soon, Ct);
        using var response = await call.WaitAsync(Soon, Ct);
        Assert.DoesNotContain("result", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_cancellation_for_another_session_or_request_does_nothing()
    {
        var session = await StartAsync();
        var other = await StartAsync();
        var call = SendAsync(Call(), session);
        await _host.Asked.Task.WaitAsync(Soon, Ct);
        foreach (var (body, from) in new[] { (Cancel(), other), (Cancel("8"), session), (Cancel("\"7\""), session) })
            using (var accepted = await SendAsync(body, from)) Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.False(_host.Withdrawn.Task.IsCompleted);
        _host.Allowed.SetResult();
        using var response = await call.WaitAsync(Soon, Ct);
        Assert.Contains("added", await response.Content.ReadAsStringAsync(Ct));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_closed_connection_withdraws_the_call(bool stream)
    {
        var session = await StartAsync();
        // A connection of its own, closed as Claude Code closes it when it gives up.
        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, _port, Ct);
            var body = Call();
            await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(
                $"POST /mcp HTTP/1.1\r\nHost: 127.0.0.1:{_port}\r\nAuthorization: Bearer secret\r\nMcp-Session-Id: {session}\r\n" +
                $"Accept: application/json{(stream ? ", text/event-stream" : "")}\r\nContent-Length: {body.Length}\r\n\r\n{body}"), Ct);
            await _host.Asked.Task.WaitAsync(Soon, Ct);
            Assert.False(_host.Withdrawn.Task.IsCompleted);
        }
        await _host.Withdrawn.Task.WaitAsync(Soon, Ct);
    }

    [Fact]
    public async Task The_end_of_the_session_withdraws_the_call()
    {
        var session = await StartAsync();
        var call = SendAsync(Call(), session);
        await _host.Asked.Task.WaitAsync(Soon, Ct);
        using var ended = await SendAsync(null, session, method: HttpMethod.Delete);
        await _host.Withdrawn.Task.WaitAsync(Soon, Ct);
        using var response = await call.WaitAsync(Soon, Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    // ---- The relay ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_relay_passes_a_cancellation_on_and_ends_the_session_with_its_input(bool cancelled)
    {
        using var pipe = new AnonymousPipeServerStream(PipeDirection.Out);
        using var input = new StreamReader(new AnonymousPipeClientStream(PipeDirection.In, pipe.ClientSafePipeHandle));
        var output = new StringWriter();
        var relay = Task.Run(() => McpRelay.RelayAsync(input, output, "secret", _port, null), Ct);
        await using (var writer = new StreamWriter(pipe) { AutoFlush = true })
        {
            await writer.WriteLineAsync(Init);
            await writer.WriteLineAsync(Call());
            await _host.Asked.Task.WaitAsync(Soon, Ct);
            Assert.False(_host.Withdrawn.Task.IsCompleted);
            if (cancelled)
            {
                await writer.WriteLineAsync(Cancel());
                await _host.Withdrawn.Task.WaitAsync(Soon, Ct);
            }
        }
        await _host.Withdrawn.Task.WaitAsync(Soon, Ct);
        await relay.WaitAsync(Soon, Ct);
        Assert.Empty(_server.Clients);
        Assert.DoesNotContain("\"id\":7", output.ToString());
    }

    [Fact]
    public async Task The_relay_gives_an_answer_already_on_its_way_before_it_ends()
    {
        _host.Allowed.SetResult();
        var output = new StringWriter();
        await McpRelay.RelayAsync(new StringReader(Init + "\n" + Call()), output, "secret", _port, null).WaitAsync(Soon, Ct);
        Assert.Contains("added", output.ToString());
    }
}
