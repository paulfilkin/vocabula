using Vocabula.Cloud;

namespace Vocabula.Ui.Views;

/// <summary>
/// What the Cloud workspace shows in screenshot mode, which signs in nowhere: an invented account with invented
/// termbases, templates and folders, for check pictures (TDD 8).  Names are vocabula's own; nothing here is real.
/// </summary>
internal static class CloudSamples
{
    public static readonly CloudAccount Account = new() { Id = "sample", Name = "Northwind Translations", TenantId = "sample", ClientId = "sample" };

    private static readonly CloudLanguage En = new("en-GB", "English (United Kingdom)");
    private static readonly CloudLanguage De = new("de-DE", "German (Germany)");
    private static readonly CloudLanguage Fr = new("fr-FR", "French (France)");
    private static readonly CloudLanguage Ja = new("ja-JP", "Japanese (Japan)");
    private static readonly CloudLanguage Es = new("es-ES", "Spanish (Spain)");

    private static readonly CloudField[] Fields =
    [
        new("1", "Subject", "entry", "picklist", ["Engineering", "Legal", "Medical"], false, false),
        new("2", "Note", "entry", "text", [], true, false),
        new("3", "Definition", "language", "text", [], false, false),
        new("4", "Status", "term", "picklist", ["Preferred", "Admitted", "Deprecated"], false, false),
        new("5", "Context", "term", "text", [], true, false),
        new("6", "Reviewed on", "term", "date", [], false, false),
    ];

    public static readonly IReadOnlyList<CloudFolder> Folders =
    [
        new("root", "", "", true),
        new("clients", "Clients", "Clients", false),
        new("pumps", "Pump Works", "Clients › Pump Works", false),
    ];

    public static readonly IReadOnlyList<CloudTermbase> Termbases =
    [
        new("s1", "Pump Works product terms", "Parts and assemblies of the PW-200 series, approved by the client's engineers.", "Pump Works", "pumps", "Pump Works", [En, De, Fr, Ja], Fields) { Entries = 1284 },
        new("s2", "Contract wording", "Clauses and defined terms from the framework agreements.", "Northwind Translations", "clients", "Clients", [En, De, Es], Fields[..4]) { Entries = 312 },
        new("s3", "Style and forbidden terms", "", "Northwind Translations", "root", "", [En, De, Fr, Es, Ja], [Fields[3]]) { Entries = 96 },
        new("s4", "Medical devices glossary", "Device names and instructions for use.", "Northwind Translations", "clients", "Clients", [En, Fr], Fields) { Entries = 2470 },
    ];

    /// <summary>Projects for the Extract workspace's Trados Cloud section (#72).</summary>
    public static readonly IReadOnlyList<CloudProject> Projects =
    [
        new("p1", "PW-200 user guide", "inProgress", new DateTime(2026, 11, 20, 9, 0, 0, DateTimeKind.Utc), "en-GB", ["de-DE", "fr-FR", "ja-JP"]),
        new("p2", "Framework agreement 2027", "completed", new DateTime(2026, 10, 2, 9, 0, 0, DateTimeKind.Utc), "en-GB", ["de-DE", "es-ES"]),
        new("p3", "Device labels", "created", new DateTime(2026, 9, 14, 9, 0, 0, DateTimeKind.Utc), "en-GB", ["fr-FR"]),
        new("p4", "Instructions for use, 2025", "archived", new DateTime(2025, 3, 8, 9, 0, 0, DateTimeKind.Utc), "en-GB", ["de-DE", "fr-FR", "es-ES", "ja-JP"]),
    ];

    public static readonly IReadOnlyList<CloudTemplate> Templates =
    [
        new("t1", "Basic", "", "system", [], Fields[..3]),
        new("t2", "Advanced", "", "system", [], Fields),
        new("t3", "Engineering", "Fields for parts lists.", "userDefined", [En, De], Fields),
    ];
}
