using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Vocabula.Core;

namespace Vocabula.Ai.Server;

/// <summary>
/// <c>Vocabula.exe --mcp-relay</c> (TDD 12): for MCP clients that only start a program and talk to it on standard input
/// and output, such as Claude Desktop.  It opens no window and stands outside the one-vocabula-per-user rule: it reads
/// each JSON-RPC message from standard input, posts it to the running vocabula's server with the token from the
/// settings, and writes the answer to standard output.  When vocabula isn't open, or other programs are switched off,
/// every request is answered with an error saying so.  <c>--port</c> and the <c>VOCABULA_MCP_TOKEN</c> environment
/// variable override the settings.  Ported from Mycelia.  Its messages are for the client's model and stay English.
/// </summary>
public static class McpRelay
{
    public const string TokenVariable = "VOCABULA_MCP_TOKEN";

    /// <summary>How long calls still open have to finish once the client has ended the input.</summary>
    private static readonly TimeSpan LastAnswers = TimeSpan.FromSeconds(2);

    /// <param name="settings">vocabula's MCP server settings, read from settings.json by the caller.</param>
    public static async Task RunAsync(McpServerSettings settings, int? portOverride)
    {
        var overrideToken = Environment.GetEnvironmentVariable(TokenVariable);
        var token = string.IsNullOrEmpty(overrideToken) ? SecretStore.Unprotect(settings.Token) : overrideToken;
        var port = portOverride ?? settings.Port;
        var refusal = string.IsNullOrEmpty(overrideToken) && (!settings.Enabled || token.Length == 0)
            ? "Other programs are switched off in vocabula: turn them on in Settings › Other programs, then connect again."
            : null;

        var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        await RelayAsync(input, output, token, port, refusal);
    }

    /// <summary>Relays from input to output until the input ends.</summary>
    /// <param name="refusal">Answers every request with this error instead, or null.</param>
    public static async Task RelayAsync(TextReader input, TextWriter output, string token, int port, string? refusal)
    {
        var writeLock = new SemaphoreSlim(1, 1);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(6) };
        var endpoint = $"http://127.0.0.1:{port}{McpServer.EndpointPath}";
        string? session = null;
        var running = new List<Task>();

        async Task Write(JsonNode message)
        {
            await writeLock.WaitAsync();
            try { await output.WriteLineAsync(message.ToJsonString()); }
            finally { writeLock.Release(); }
        }

        async Task Relay(string line)
        {
            JsonNode? node;
            try { node = JsonNode.Parse(line); }
            catch (JsonException) { return; }
            var ids = (node is JsonArray batch ? batch.OfType<JsonObject>() : node is JsonObject single ? [single] : [])
                .Where(m => m["method"] is not null && m["id"] is not null).Select(m => m["id"]!.DeepClone()).ToList();

            async Task Fail(string message)
            {
                foreach (var id in ids)
                    await Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = -32000, ["message"] = message } });
            }

            if (refusal is not null) { await Fail(refusal); return; }
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(line, new UTF8Encoding(false), "application/json") };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            if (session is not null) request.Headers.TryAddWithoutValidation("Mcp-Session-Id", session);
            HttpResponseMessage response;
            try { response = await http.SendAsync(request); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                await Fail(ex is TaskCanceledException
                    ? "vocabula didn't answer in time."
                    : "vocabula isn't open (or isn't letting other programs in). Open vocabula, check Settings › Other programs, then try again.");
                return;
            }
            using (response)
            {
                if (response.Headers.TryGetValues("Mcp-Session-Id", out var values)) session = values.FirstOrDefault() ?? session;
                var body = await response.Content.ReadAsStringAsync();
                if (response.StatusCode == HttpStatusCode.Accepted || body.Trim().Length == 0) return;
                if (!response.IsSuccessStatusCode && !body.TrimStart().StartsWith("{\"jsonrpc", StringComparison.Ordinal))
                {
                    string? why = null;
                    try { why = (JsonNode.Parse(body) as JsonObject)?["error"]?.ToString(); }
                    catch (JsonException) { }
                    await Fail(response.StatusCode == HttpStatusCode.NotFound
                        ? "vocabula was restarted since this connection began: reconnect to start again."
                        : $"vocabula refused the request: {why ?? response.ReasonPhrase}");
                    return;
                }
                await Write(JsonNode.Parse(body)!);
            }
        }

        while (await input.ReadLineAsync() is { } line)
        {
            if (line.Trim().Length == 0) continue;
            // initialize is relayed before anything else is read, so later messages carry the session it starts.
            var task = Relay(line);
            if (line.Contains("\"initialize\"", StringComparison.Ordinal)) await task;
            else running.Add(task);
            running.RemoveAll(t => t.IsCompleted);
        }
        // The client has gone: end the session, which withdraws an approval still waiting for one of its calls (#160).
        await Task.WhenAny(Task.WhenAll(running), Task.Delay(LastAnswers));
        if (session is not null && refusal is null)
        {
            try
            {
                using var end = new HttpRequestMessage(HttpMethod.Delete, endpoint);
                end.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                end.Headers.TryAddWithoutValidation("Mcp-Session-Id", session);
                using var _ = await http.SendAsync(end);
                // The calls just withdrawn end without an answer; closing the client under them would write an error for each.
                await Task.WhenAny(Task.WhenAll(running), Task.Delay(LastAnswers));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
            }
        }
    }
}
