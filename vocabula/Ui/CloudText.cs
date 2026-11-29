using System.Globalization;
using Vocabula.Cloud;
using Vocabula.Resources;

namespace Vocabula.Ui;

/// <summary>Trados Cloud's problems in the interface language (TDD 6.3, 13).</summary>
public static class CloudText
{
    /// <summary>
    /// A problem as a sentence: <c>Cloud_Err&lt;code&gt;</c> with its values, which are inserted as they are (hosts and the
    /// service's own messages, in English, keep their direction), and the trace id after it when the service gave one.
    /// </summary>
    public static string Describe(CloudFailure? failure)
    {
        if (failure is null) return "";
        var text = Strings.ResourceManager.GetString("Cloud_Err" + failure.Problem, Strings.Culture) ?? failure.ToString();
        var values = failure.Values.Select(v => (object)LanguageManager.Data(Convert.ToString(v, CultureInfo.InvariantCulture) ?? "")).ToArray();
        var sentence = string.Format(CultureInfo.CurrentCulture, text, values).Trim();
        return failure.TraceId.Length == 0 ? sentence : sentence + " " + string.Format(Strings.Cloud_TraceId, LanguageManager.Data(failure.TraceId));
    }

    /// <summary>An account's name as people see it: the name given, the account ID, or "New account".</summary>
    public static string NameOf(CloudAccount account) =>
        account.Name.Trim() is { Length: > 0 } name ? name : account.TenantId.Trim() is { Length: > 0 } id ? id : Strings.Opt_CloudNew;
}
