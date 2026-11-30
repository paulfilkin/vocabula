using Vocabula.Cloud;
using Vocabula.Resources;

namespace Vocabula.Ai.Mcp;

/// <summary>
/// Signing in to an MCP server with a Trados Cloud account (#66): the account's client ID and secret give the same
/// token the Cloud workspace uses (<see cref="TradosCloudClient.AccessTokenAsync"/>), kept with the account and shared,
/// so a server such as Weava costs no extra sign-ins.  The application says where the accounts are; the Settings window
/// points it at the accounts it is editing while it is open.
/// </summary>
public static class McpTradosSignIn
{
    /// <summary>The Trados Cloud accounts, set by the application.</summary>
    public static Func<CloudSettings>? Accounts { get; set; }

    /// <summary>Saves the accounts once a new token is kept, set by the application.</summary>
    public static Action? Save { get; set; }

    /// <summary>The token kept for an account, without signing in (for ending a session); null for none.</summary>
    public static string? KeptToken(string accountId) =>
        Accounts?.Invoke().Accounts.FirstOrDefault(a => a.Id == accountId)?.GetToken() is { Length: > 0 } token ? token : null;

    /// <summary>The account's token, renewed when <paramref name="renew"/> (a server refused the one kept).</summary>
    public static async Task<string> TokenAsync(string accountId, bool renew, CancellationToken cancel)
    {
        var account = Accounts?.Invoke().Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account is null || !account.IsConfigured) throw new McpException(Strings.McpSrv_TradosNoAccount);
        try
        {
            return await new TradosCloudClient(account, Save).AccessTokenAsync(renew, cancel);
        }
        catch (CloudException ex)
        {
            throw new McpException(string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.McpSrv_TradosSignInFailed, AssistantText.Describe(ex)));
        }
    }
}

/// <summary>Servers vocabula knows by name (#66).</summary>
public static class McpPresets
{
    /// <summary>Weava's MCP server, as RWS publishes it.</summary>
    public const string WeavaUrl = "https://api.eu.t2.trados.com/integrations/mcp";

    /// <summary>Whether a server is Weava's, by its address.</summary>
    public static bool IsWeava(McpServerConfig config) => IsWeava(config.Url);

    public static bool IsWeava(string url) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) && uri.Host.EndsWith(".t2.trados.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Weava as a server: its address, tools that only read allowed and the others asked about, signing in with the
    /// Trados Cloud account given, or in the browser without one.
    /// </summary>
    public static McpServerConfig Weava(string? tradosAccount, IEnumerable<string> takenIds)
    {
        var config = new McpServerConfig
        {
            Name = "Weava",
            Id = McpServerConfig.MakeId("weava", takenIds),
            Transport = McpTransportKind.Http,
            Url = WeavaUrl,
            AllowReadOnlyTools = true,
            DefaultPolicy = ToolPolicy.Ask,
            TradosAccount = tradosAccount ?? "",
        };
        config.OAuth.Enabled = config.TradosAccount.Length == 0;
        return config;
    }
}
