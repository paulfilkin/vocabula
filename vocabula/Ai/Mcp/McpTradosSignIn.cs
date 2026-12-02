using Vocabula.Cloud;
using Vocabula.Core;
using Vocabula.Resources;

namespace Vocabula.Ai.Mcp;

/// <summary>
/// Signing in to an MCP server with a Trados Cloud account (#66): the account's client ID and secret give the same
/// token the Cloud workspace uses (<see cref="TradosCloudClient.AccessTokenAsync"/>), kept with the account and shared,
/// so a server such as Weava costs no extra sign-ins.  Weava can also have a client ID and secret of its own (#110),
/// whose token is kept with the server.  The application says where the accounts are; the Settings window points it at
/// the accounts it is editing while it is open.
/// </summary>
public static class McpTradosSignIn
{
    /// <summary>The Trados Cloud accounts, set by the application.</summary>
    public static Func<CloudSettings>? Accounts { get; set; }

    /// <summary>Saves the accounts once a new token is kept, set by the application.</summary>
    public static Action? Save { get; set; }

    /// <summary>The sign-in service's token address for a server's own credentials; only the tests change it.</summary>
    public static string AuthAddress { get; set; } = TradosCloudClient.AuthUrl;

    /// <summary>The token kept for an account, without signing in (for ending a session); null for none.</summary>
    public static string? KeptToken(string accountId) =>
        Accounts?.Invoke().Accounts.FirstOrDefault(a => a.Id == accountId)?.GetToken() is { Length: > 0 } token ? token : null;

    /// <summary>The token kept for a server: its account's, or its own credentials' (#110); null for none.</summary>
    public static string? KeptToken(McpServerConfig config) =>
        config.TradosAccount.Length > 0 ? KeptToken(config.TradosAccount)
        : config.Credentials.Token.Length > 0 ? SecretStore.Unprotect(config.Credentials.Token) : null;

    /// <summary>The account's token, renewed when <paramref name="renew"/> (a server refused the one kept).</summary>
    public static async Task<string> TokenAsync(string accountId, bool renew, CancellationToken cancel)
    {
        var account = Accounts?.Invoke().Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account is null || !account.HasCredentials) throw new McpException(Strings.McpSrv_TradosNoAccount);
        try
        {
            return await new TradosCloudClient(account, Save).AccessTokenAsync(renew, cancel);
        }
        catch (CloudException ex)
        {
            throw new McpException(string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.McpSrv_TradosSignInFailed, AssistantText.Describe(ex)));
        }
    }

    /// <summary>
    /// Weava's token (#110): its Trados Cloud account's when one is chosen, otherwise its own client ID and secret's, kept
    /// with the server until five minutes before it expires; <see cref="McpOAuth.TokensChanged"/> has the application
    /// save a new one.
    /// </summary>
    public static async Task<string> TokenAsync(McpServerConfig config, bool renew, CancellationToken cancel)
    {
        if (config.TradosAccount.Length > 0) return await TokenAsync(config.TradosAccount, renew, cancel);
        var own = config.Credentials;
        if (!own.IsSet) throw new McpException(Strings.McpSrv_WeavaNoCredentials);
        string clientId = own.ClientId.Trim();
        if (!renew && own.TokenClient == clientId && own.TokenExpiresUtc - TradosCloudClient.TokenMargin > DateTime.UtcNow && own.Token.Length > 0)
            return SecretStore.Unprotect(own.Token);
        try
        {
            var (token, seconds) = await TradosCloudClient.RequestTokenAsync(null, AuthAddress, clientId, SecretStore.Unprotect(own.ClientSecret), cancel);
            own.Token = SecretStore.Protect(token);
            own.TokenClient = clientId;
            own.TokenExpiresUtc = DateTime.UtcNow.AddSeconds(seconds);
            Log.Info($"Weava: new access token, valid for {seconds / 3600.0:0.#} hours");
            McpOAuth.RaiseTokensChanged(config);
            return token;
        }
        catch (CloudException ex)
        {
            throw new McpException(ex.Failure.Problem == CloudProblem.SignInRefused
                ? string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.McpSrv_WeavaCredentialsRefused, AssistantText.Data(ex.Failure.Values.FirstOrDefault()?.ToString()))
                : string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.McpSrv_TradosSignInFailed, AssistantText.Describe(ex)));
        }
    }
}

/// <summary>Servers vocabula knows by name (#66, #110).</summary>
public static class McpPresets
{
    /// <summary>Weava's MCP server, as RWS publishes it.</summary>
    public const string WeavaUrl = "https://api.eu.t2.trados.com/integrations/mcp";

    /// <summary>Whether a server is Weava's, by its address.</summary>
    public static bool IsWeava(McpServerConfig config) => config.Transport == McpTransportKind.Http && IsWeava(config.Url);

    public static bool IsWeava(string url) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
        && (uri.Host.EndsWith(".t2.trados.com", StringComparison.OrdinalIgnoreCase) || (TestHost.Value is { } host && uri.Host == host));

    /// <summary>A host the tests treat as Weava's (their stand-in server), for the test that sets it alone.</summary>
    internal static readonly AsyncLocal<string?> TestHost = new();

    /// <summary>
    /// Weava as a server: its address, tools that only read allowed and the others asked about, signing in with the
    /// Trados Cloud account given or with a client ID and secret of its own; never in the browser (#110).
    /// </summary>
    public static McpServerConfig Weava(string? tradosAccount, IEnumerable<string> takenIds) => new()
    {
        Name = "Weava",
        Id = McpServerConfig.MakeId("weava", takenIds),
        Transport = McpTransportKind.Http,
        Url = WeavaUrl,
        AllowReadOnlyTools = true,
        DefaultPolicy = ToolPolicy.Ask,
        TradosAccount = tradosAccount ?? "",
    };

    /// <summary>
    /// A Weava server saved before #110, or set up as a generic server, put right: no browser sign-in and no headers, as
    /// Weava signs in with a client ID and secret alone.  Its tool policies are kept.  Whether anything changed.
    /// </summary>
    public static bool Correct(McpServerConfig config)
    {
        if (!IsWeava(config) || (!config.OAuth.Enabled && config.Headers.Count == 0)) return false;
        config.OAuth = new McpOAuthSettings();
        config.Headers = new();
        return true;
    }

    /// <summary>The text Weava's server answers with once a tenant's daily allowance of tool calls is used up.</summary>
    public static bool IsDailyLimit(string? text) =>
        text?.Contains("daily usage limit reached", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>The name of the tool that starts a transformation; absent when RWS hasn't enabled them for the account.</summary>
    public const string TransformationTool = "start_transformation";
}
