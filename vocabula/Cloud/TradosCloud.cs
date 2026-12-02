using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Vocabula.Core;

namespace Vocabula.Cloud;

/// <summary>
/// Settings › Trados Cloud (TDD 13, #17): the Trados Cloud accounts vocabula works in, and which one is used when
/// nothing says.  Each account keeps its own secret and token, encrypted.
/// </summary>
public sealed class CloudSettings
{
    /// <summary>The account used when nothing names one (its <see cref="CloudAccount.Id"/>).</summary>
    public string DefaultAccountId { get; set; } = "";

    public List<CloudAccount> Accounts { get; set; } = [];

    /// <summary>The accounts with an account ID, client ID and secret.</summary>
    [JsonIgnore]
    public IReadOnlyList<CloudAccount> Ready => Accounts.Where(a => a.IsConfigured).ToList();

    /// <summary>The accounts with a client ID and secret, which is all a sign-in to Weava needs (#110).</summary>
    [JsonIgnore]
    public IReadOnlyList<CloudAccount> WithCredentials => Accounts.Where(a => a.HasCredentials).ToList();

    [JsonIgnore]
    public CloudAccount? Default => Ready.FirstOrDefault(a => a.Id == DefaultAccountId) ?? Ready.FirstOrDefault();

    /// <summary>An account by its Id, its name (any case) or its Trados account ID; the default one when none is named.</summary>
    public CloudAccount? Find(string? which)
    {
        if (string.IsNullOrWhiteSpace(which)) return Default;
        which = which.Trim();
        var ready = Ready;
        return ready.FirstOrDefault(a => a.Id == which)
            ?? ready.FirstOrDefault(a => string.Equals(a.Name.Trim(), which, StringComparison.CurrentCultureIgnoreCase))
            ?? ready.FirstOrDefault(a => string.Equals(a.TenantId.Trim(), which, StringComparison.OrdinalIgnoreCase));
    }

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>A working copy for the Settings window (secrets and tokens stay encrypted).</summary>
    public CloudSettings Clone() =>
        System.Text.Json.JsonSerializer.Deserialize<CloudSettings>(System.Text.Json.JsonSerializer.Serialize(this)) ?? new CloudSettings();
}

/// <summary>
/// One Trados Cloud account: a Trados Cloud application's credentials (Integrations › Applications › API Access) and
/// the account (tenant) it belongs to.  The secret and the access token are encrypted with DPAPI for the Windows user.
/// </summary>
public sealed class CloudAccount
{
    public string Id { get; set; } = CloudSettings.NewId();

    /// <summary>The person's name for it (for example "ACME production"); empty until given.</summary>
    public string Name { get; set; } = "";

    public string Region { get; set; } = "eu";
    public string ApiHost { get; set; } = "api.eu.cloud.trados.com";
    public string UiHost { get; set; } = "eu.cloud.trados.com";

    /// <summary>The Trados account ID (Manage Account › Account Information), sent as X-LC-Tenant.</summary>
    public string TenantId { get; set; } = "";
    public string ClientId { get; set; } = "";

    /// <summary>The client secret, encrypted (<see cref="SecretStore"/>).</summary>
    public string ClientSecret { get; set; } = "";

    /// <summary>The last access token, encrypted, kept because the sign-in service allows 16 tokens a day.</summary>
    public string Token { get; set; } = "";

    /// <summary>The client ID the token was issued for.</summary>
    public string TokenClient { get; set; } = "";
    public DateTime TokenExpiresUtc { get; set; }

    [JsonIgnore]
    public bool IsConfigured => TenantId.Trim().Length > 0 && HasCredentials;

    /// <summary>A client ID and secret, enough for a token (Weava needs no account ID, #110).</summary>
    [JsonIgnore]
    public bool HasCredentials => ClientId.Trim().Length > 0 && ClientSecret.Length > 0;

    public string GetSecret() => ClientSecret.Length > 0 ? SecretStore.Unprotect(ClientSecret) : "";

    /// <summary>A secret other than the one kept makes the token go too.</summary>
    public void SetSecret(string? secret)
    {
        var value = secret?.Trim() ?? "";
        if (value != GetSecret()) ForgetToken();
        ClientSecret = value.Length > 0 ? SecretStore.Protect(value) : "";
    }

    public string GetToken() => Token.Length > 0 ? SecretStore.Unprotect(Token) : "";

    public void SetToken(string token) => Token = SecretStore.Protect(token);

    public void ForgetToken()
    {
        Token = "";
        TokenClient = "";
        TokenExpiresUtc = default;
    }
}

/// <summary>A Trados Cloud region and its hosts, as the global region service lists them.</summary>
public sealed record CloudRegion(string Code, string Name, string Location, string ApiHost, string UiHost)
{
    public string DisplayName => Location.Length > 0 ? Location : Name;
}

/// <summary>What Test the connection found: the service user, its folder, the account, and what it can see.</summary>
public sealed record CloudConnection(string UserName, string Folder, string AccountName, string AccountId, int Termbases, int Projects);

/// <summary>What went wrong with Trados Cloud, worded by the application from <c>Cloud_Err&lt;code&gt;</c> (TDD 6.3).</summary>
public enum CloudProblem
{
    /// <summary>The account has no account ID, client ID or secret.</summary>
    NotSetUp,
    /// <summary>The sign-in service couldn't be reached; values: its host, the system's reason.</summary>
    SignInUnreachable,
    /// <summary>The sign-in service refused the client ID and secret; value: its reason.</summary>
    SignInRefused,
    /// <summary>Signing in failed otherwise; values: status code, reason.</summary>
    SignInFailed,
    /// <summary>The sign-in service answered without a token.</summary>
    NoToken,
    /// <summary>The API couldn't be reached; values: its host, the system's reason.</summary>
    Unreachable,
    /// <summary>401 with a token the sign-in service gave: the account ID is wrong; value: the service's message.</summary>
    WrongAccount,
    /// <summary>403: the application's service user may not do this; value: the service's message.</summary>
    NotAllowed,
    /// <summary>429 and longer to wait than a minute; value: the service's message.</summary>
    RateLimited,
    /// <summary>404; value: the service's message.</summary>
    NotFound,
    /// <summary>Any other refusal; values: status code, the service's message.</summary>
    Refused,
    /// <summary>The answer wasn't the JSON expected; value: the reader's reason.</summary>
    BadAnswer,
    /// <summary>An export or import job ended other than done; value: its status (and the service's message).</summary>
    JobFailed,
    /// <summary>A job wasn't done in the time vocabula waits; value: the minutes.</summary>
    JobTooLong,
    /// <summary>A cloud termbase's languages or fields changed since its working copy was made; value: its name.</summary>
    StructureChanged,
}

/// <summary>A problem and the values its sentence needs, with the service's error code when it gave one.</summary>
public sealed class CloudFailure(CloudProblem problem, params object[] values)
{
    public CloudProblem Problem { get; } = problem;
    public object[] Values { get; } = values;

    /// <summary>The service's own error code (<c>errorCode</c>), for the log.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>The HTTP status, 0 when there was none.</summary>
    public int Status { get; init; }

    /// <summary>The service's trace id (X-LC-TraceId), which its support asks for; empty when there was none.</summary>
    public string TraceId { get; init; } = "";

    public override string ToString() => (Values.Length == 0 ? Problem.ToString() : $"{Problem} ({string.Join(", ", Values)})") + (ErrorCode is null ? "" : $" [{ErrorCode}]") + (TraceId.Length == 0 ? "" : $" trace {TraceId}");
}

/// <summary>A refusal or failure from Trados Cloud; the message is English, for the log.</summary>
public sealed class CloudException(CloudFailure failure) : Exception(failure.ToString())
{
    public CloudFailure Failure { get; } = failure;
}

/// <summary>
/// The Trados Cloud Public API: a client-credentials token from the sign-in service for a Trados Cloud application's
/// client ID and secret, sent as a Bearer token with the account's X-LC-Tenant header to
/// https://api.{region}.cloud.trados.com/public-api/v1/.  The sign-in service allows 16 tokens a day, so the token is kept
/// (encrypted) in the settings and reused until five minutes before it expires; one refused with 401 is renewed once.
/// Requests go one at a time; on 429 the client waits until X-RateLimit-Reset (up to a minute) and tries once more.
/// Copied from multifariousStudio's Services/TradosCloud.cs, with its messages turned into <see cref="CloudProblem"/>
/// codes so the interface text lives in the resources (TDD 6.3).
/// </summary>
public sealed class TradosCloudClient
{
    public const string AuthUrl = "https://sdl-prod.eu.auth0.com/oauth/token";
    public const string Audience = "https://api.sdl.com";
    public const string RegionsUrl = "https://api.cloud.trados.com/global-region/v1/regions";

    public static readonly TimeSpan TokenMargin = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan JsonTimeout = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan FileTimeout = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan LongestRateLimitWait = TimeSpan.FromSeconds(60);

    /// <summary>The regions Trados Cloud had when this was written, for when the list can't be fetched.</summary>
    public static readonly IReadOnlyList<CloudRegion> KnownRegions =
    [
        new("eu", "EU", "EU (Frankfurt, DE)", "api.eu.cloud.trados.com", "eu.cloud.trados.com"),
        new("ca", "CA", "CA (Central, CA)", "api.ca.cloud.trados.com", "ca.cloud.trados.com"),
    ];

    private static readonly HttpClient SharedHttp = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    private readonly HttpClient _http;
    private readonly Action _save;

    /// <param name="account">The account; a new token is written into it.</param>
    /// <param name="save">Saves the settings after a new token (null for a trial that isn't kept).</param>
    /// <param name="http">For the tests: a client over a stand-in handler.</param>
    public TradosCloudClient(CloudAccount account, Action? save, HttpClient? http = null)
    {
        Account = account;
        _save = save ?? (() => { });
        _http = http ?? SharedHttp;
    }

    public CloudAccount Account { get; }

    /// <summary>The sign-in address; only the tests change it.</summary>
    public string AuthAddress { get; init; } = AuthUrl;

    /// <summary>The API's base address; a host given with http:// or https:// is used as it is (for a stand-in server).</summary>
    public string BaseUrl => Account.ApiHost.Trim().StartsWith("http", StringComparison.OrdinalIgnoreCase)
        ? Account.ApiHost.Trim().TrimEnd('/') + "/public-api/v1/"
        : $"https://{Account.ApiHost.Trim().TrimEnd('/')}/public-api/v1/";

    // ---- Regions ----

    /// <summary>The regions the global region service lists, or <see cref="KnownRegions"/> when it can't be read.</summary>
    public static async Task<IReadOnlyList<CloudRegion>> GetRegionsAsync(CancellationToken cancel, HttpClient? http = null)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var text = await (http ?? SharedHttp).GetStringAsync(RegionsUrl, timeout.Token);
            return ParseRegions(text);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return KnownRegions;
        }
    }

    /// <summary>The regions in the region service's answer, or <see cref="KnownRegions"/> when it holds none.</summary>
    public static IReadOnlyList<CloudRegion> ParseRegions(string json)
    {
        var regions = new List<CloudRegion>();
        try
        {
            foreach (var node in JsonNode.Parse(json)?["regions"]?.AsArray() ?? [])
            {
                var code = Text(node?["regionCode"]);
                var api = Text(node?["endpoints"]?["apiEndpoint"]);
                if (code.Length == 0 || api.Length == 0) continue;
                regions.Add(new CloudRegion(code, Text(node?["name"]) is { Length: > 0 } name ? name : code.ToUpperInvariant(), Text(node?["location"]), api,
                    Text(node?["endpoints"]?["uiEndpoint"]) is { Length: > 0 } ui ? ui : $"{code}.cloud.trados.com"));
            }
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            return KnownRegions;
        }
        return regions.Count > 0 ? regions : KnownRegions;
    }

    private static string Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";

    // ---- Token ----

    private string ClientKey => Account.ClientId.Trim();

    /// <summary>
    /// The account's access token, kept and reused as for every request (#66: an MCP server signed in with this account
    /// shares it); renewed when <paramref name="renew"/>.  A client ID and secret are enough: Weava needs no account ID
    /// (#110).
    /// </summary>
    public Task<string> AccessTokenAsync(bool renew, CancellationToken cancel) => TokenAsync(renew, needsAccountId: false, cancel);

    private Task<string> TokenAsync(bool renew, CancellationToken cancel) => TokenAsync(renew, needsAccountId: true, cancel);

    private async Task<string> TokenAsync(bool renew, bool needsAccountId, CancellationToken cancel)
    {
        if (needsAccountId ? !Account.IsConfigured : !Account.HasCredentials) throw new CloudException(new CloudFailure(CloudProblem.NotSetUp));
        if (!renew && Account.TokenClient == ClientKey && Account.TokenExpiresUtc - TokenMargin > DateTime.UtcNow && Account.GetToken() is { Length: > 0 } kept)
            return kept;

        var (token, seconds) = await RequestTokenAsync(_http, AuthAddress, ClientKey, Account.GetSecret(), cancel);
        Account.SetToken(token);
        Account.TokenClient = ClientKey;
        Account.TokenExpiresUtc = DateTime.UtcNow.AddSeconds(seconds);
        _save();
        Log.Info($"Trados Cloud: new access token for {Account.ApiHost}, valid for {seconds / 3600.0:0.#} hours");
        return token;
    }

    /// <summary>
    /// A client-credentials token for a client ID and secret from the sign-in service, with the seconds it lasts.  Also
    /// used for Weava's own client ID and secret (#110).
    /// </summary>
    /// <param name="http">The client to send it with; null for the shared one.</param>
    /// <param name="authAddress">The sign-in service's token address; only the tests change it.</param>
    public static async Task<(string Token, int Seconds)> RequestTokenAsync(HttpClient? http, string authAddress, string clientId, string secret, CancellationToken cancel)
    {
        var body = new JsonObject
        {
            ["client_id"] = clientId.Trim(),
            ["client_secret"] = secret,
            ["grant_type"] = "client_credentials",
            ["audience"] = Audience,
        };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(JsonTimeout);
        HttpResponseMessage response;
        try
        {
            response = await (http ?? SharedHttp).PostAsync(authAddress, new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), timeout.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            throw new CloudException(new CloudFailure(CloudProblem.SignInUnreachable, new Uri(authAddress).Host, ex.Message));
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancel);
            if (!response.IsSuccessStatusCode)
            {
                var reason = TryRead(text, "error_description") ?? TryRead(text, "error") ?? response.ReasonPhrase ?? "";
                throw new CloudException(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    ? new CloudFailure(CloudProblem.SignInRefused, reason) { Status = (int)response.StatusCode }
                    : new CloudFailure(CloudProblem.SignInFailed, (int)response.StatusCode, reason) { Status = (int)response.StatusCode });
            }
            JsonNode? json;
            try { json = JsonNode.Parse(text); }
            catch (System.Text.Json.JsonException ex) { throw new CloudException(new CloudFailure(CloudProblem.BadAnswer, ex.Message)); }
            var token = Text(json?["access_token"]);
            if (token.Length == 0) throw new CloudException(new CloudFailure(CloudProblem.NoToken));
            var seconds = json?["expires_in"] is JsonValue e && e.TryGetValue<int>(out var s) ? s : 86400;
            return (token, seconds);
        }
    }

    // ---- Test the connection ----

    /// <summary>
    /// Signs in and asks who the application's service user is, which account the credentials belong to and how many
    /// termbases and projects it can see (Settings › Trados Cloud, Test the connection).
    /// </summary>
    public async Task<CloudConnection> TestAsync(CancellationToken cancel)
    {
        var me = await GetAsync("users/me?fields=name,location.name", cancel);
        var termbases = await GetAsync("termbases?top=1&fields=id", cancel);
        var projects = await GetAsync("projects?top=1&fields=id", cancel);
        JsonNode? accounts = null;
        try { accounts = await GetAsync("accounts", cancel); }
        catch (CloudException) { /* An older service or a narrower service user; the name is a nicety. */ }
        var account = (accounts?["items"] as JsonArray)?.FirstOrDefault();
        return new CloudConnection(
            Text(me?["name"]),
            Text(me?["location"]?["name"]),
            WebUtility.HtmlDecode(Text(account?["name"])),
            Text(account?["id"]),
            Count(termbases),
            Count(projects));
    }

    /// <summary>A list's <c>itemCount</c>, or how many items it holds when the service leaves that out.</summary>
    public static int Count(JsonNode? list) =>
        list?["itemCount"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : (list?["items"] as JsonArray)?.Count ?? 0;

    private static string? TryRead(string json, string name)
    {
        try { return JsonNode.Parse(json)?[name]?.ToString(); }
        catch (System.Text.Json.JsonException) { return null; }
    }

    // ---- Requests ----

    public Task<JsonNode?> GetAsync(string path, CancellationToken cancel) => SendJsonAsync(HttpMethod.Get, path, null, cancel);

    public async Task<JsonNode?> SendJsonAsync(HttpMethod method, string path, JsonNode? body, CancellationToken cancel)
    {
        using var response = await SendAsync(() =>
        {
            var request = new HttpRequestMessage(method, BaseUrl + path.TrimStart('/'));
            if (body != null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            return request;
        }, JsonTimeout, cancel);
        var text = await response.Content.ReadAsStringAsync(cancel);
        try
        {
            return text.Trim().Length == 0 ? null : JsonNode.Parse(text);
        }
        catch (System.Text.Json.JsonException ex)
        {
            throw new CloudException(new CloudFailure(CloudProblem.BadAnswer, ex.Message));
        }
    }

    /// <summary>A multipart upload: the "properties" JSON part first (when given), then the "file" part.</summary>
    public async Task<JsonNode?> UploadAsync(string path, JsonObject? properties, string filePath, CancellationToken cancel)
    {
        using var response = await SendAsync(() =>
        {
            // Written as in the documented raw request: quoted part names (.NET leaves simple names unquoted) and the
            // file name as plain UTF-8 in quotes, the way browsers send it (RFC 7578), not as filename*.
            var content = new MultipartFormDataContent { HeaderEncodingSelector = (_, _) => Encoding.UTF8 };
            if (properties != null)
            {
                var json = new StringContent(properties.ToJsonString(), Encoding.UTF8, "application/json");
                json.Headers.TryAddWithoutValidation("Content-Disposition", "form-data; name=\"properties\"");
                content.Add(json);
            }
            var file = new StreamContent(File.OpenRead(filePath));
            file.Headers.ContentType = new MediaTypeHeaderValue(ContentTypeOf(filePath));
            file.Headers.TryAddWithoutValidation("Content-Disposition", $"form-data; name=\"file\"; filename=\"{Path.GetFileName(filePath).Replace("\"", "%22")}\"");
            content.Add(file);
            return new HttpRequestMessage(HttpMethod.Post, BaseUrl + path.TrimStart('/')) { Content = content };
        }, FileTimeout, cancel);
        var text = await response.Content.ReadAsStringAsync(cancel);
        try
        {
            return text.Trim().Length == 0 ? null : JsonNode.Parse(text);
        }
        catch (System.Text.Json.JsonException ex)
        {
            throw new CloudException(new CloudFailure(CloudProblem.BadAnswer, ex.Message));
        }
    }

    /// <summary>
    /// Downloads into a new temporary file in the folder (never over an existing file) and returns it with the file's
    /// name, from Content-Disposition (filename* first) or the fallback name.  The caller decides where it goes.
    /// </summary>
    public async Task<(string TempPath, string FileName)> DownloadAsync(string path, string folder, string fallbackName, CancellationToken cancel)
    {
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, BaseUrl + path.TrimStart('/')), FileTimeout, cancel);
        var disposition = response.Content.Headers.ContentDisposition;
        var name = (disposition?.FileNameStar ?? disposition?.FileName)?.Trim('"') is { Length: > 0 } given ? given : fallbackName;
        name = string.Concat(Path.GetFileName(name).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, $".download-{Guid.NewGuid():N}.part");
        try
        {
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                await response.Content.CopyToAsync(output, cancel);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
        return (temp, name);
    }

    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> make, TimeSpan limit, CancellationToken cancel)
    {
        await OneAtATime.WaitAsync(cancel);
        try
        {
            bool renewed = false, waited = false;
            while (true)
            {
                var token = await TokenAsync(false, cancel);
                using var request = make();
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.Add("X-LC-Tenant", Account.TenantId.Trim());
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                timeout.CancelAfter(limit);
                HttpResponseMessage response;
                try
                {
                    response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                }
                catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !cancel.IsCancellationRequested))
                {
                    throw new CloudException(new CloudFailure(CloudProblem.Unreachable, Account.ApiHost.Trim(), ex.Message));
                }
                Log.Info($"Trados Cloud: {request.Method} {request.RequestUri?.AbsolutePath} -> {(int)response.StatusCode}");
                if (response.IsSuccessStatusCode) return response;

                using (response)
                {
                    if (response.StatusCode == HttpStatusCode.Unauthorized && !renewed)
                    {
                        // The kept token was refused (revoked, or the application changed): one new one, then give up.
                        renewed = true;
                        await TokenAsync(true, cancel);
                        continue;
                    }
                    if ((int)response.StatusCode == 429 && !waited && RateLimitWait(response) is { } wait && wait <= LongestRateLimitWait)
                    {
                        waited = true;
                        Log.Info($"Trados Cloud: rate limit reached, waiting {wait.TotalSeconds:0} s");
                        await Task.Delay(wait, cancel);
                        continue;
                    }
                    throw new CloudException(await ErrorAsync(response, cancel));
                }
            }
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    private static TimeSpan? RateLimitWait(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("X-RateLimit-Reset", out var values)
            && DateTimeOffset.TryParse(values.FirstOrDefault(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var reset))
        {
            var wait = reset - DateTimeOffset.UtcNow;
            return wait < TimeSpan.Zero ? TimeSpan.FromSeconds(1) : wait + TimeSpan.FromSeconds(1);
        }
        return null;
    }

    /// <summary>The refusal as a problem: the service's message and details, its error code and the trace id.</summary>
    internal static async Task<CloudFailure> ErrorAsync(HttpResponseMessage response, CancellationToken cancel)
    {
        var text = await response.Content.ReadAsStringAsync(cancel);
        var trace = response.Headers.TryGetValues("X-LC-TraceId", out var traces) ? traces.FirstOrDefault() ?? "" : "";
        string? code = null;
        var message = response.ReasonPhrase ?? "";
        try
        {
            var json = JsonNode.Parse(text);
            code = json?["errorCode"]?.ToString();
            if (json?["message"]?.ToString() is { Length: > 0 } said) message = said;
            var details = (json?["details"] as JsonArray)?.Select(d => $"{d?["name"]}: {d?["code"]}{(d?["value"] is { } v ? $" ({v})" : "")}").ToList();
            if (details is { Count: > 0 }) message += " " + string.Join("; ", details);
        }
        catch (System.Text.Json.JsonException)
        {
        }
        var status = (int)response.StatusCode;
        var failure = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => CloudProblem.WrongAccount,
            HttpStatusCode.Forbidden => CloudProblem.NotAllowed,
            HttpStatusCode.NotFound => CloudProblem.NotFound,
            (HttpStatusCode)429 => CloudProblem.RateLimited,
            _ => CloudProblem.Refused,
        };
        object[] values = failure == CloudProblem.Refused ? [status, message] : [message];
        return new CloudFailure(failure, values) { ErrorCode = code, Status = status, TraceId = trace };
    }

    private static string ContentTypeOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".sdlxliff" or ".xliff" or ".xlf" or ".xml" or ".tbx" or ".xdt" => "application/xml",
        ".json" => "application/json",
        ".zip" => "application/zip",
        _ => "application/octet-stream",
    };
}
