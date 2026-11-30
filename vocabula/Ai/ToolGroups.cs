namespace Vocabula.Ai;

/// <summary>
/// The tools in groups, so a model on this computer is sent only the ones a request is likely to need: in HoboLibris
/// the tool definitions were two thirds of a small model's prompt (LLM_Assistant_Approach 4).  It gets the tools of no
/// group (reading, searching, showing, the help) and the editing group, and asks for another with use_tools.  Hosted
/// models get every tool: with about 30, groups cost them more than they saved (HoboLibris, 26 November 2026).
/// Every new tool gets a group, or it is sent with every request.
/// </summary>
public static class ToolGroups
{
    public const string Editing = "editing";
    public const string Checking = "checking";
    public const string Extraction = "extraction";
    public const string Cloud = "cloud";

    /// <summary>The groups use_tools can add, with what each is for (for the model).</summary>
    public static readonly IReadOnlyList<(string Name, string Purpose)> Optional =
    [
        (Editing, "add, change and delete entries, and change many entries at once"),
        (Checking, "find duplicate entries and merge them, run filters, find entries with missing terms or fields, problems or inconsistent translations, and check a termbase is ready for AI translation"),
        (Extraction, "find candidate terms and their translations in files and Studio projects, review them and add them to a termbase"),
        (Cloud, "termbases in Trados Cloud: list, read and search them, open one to change it, save the changes, and upload a termbase"),
    ];

    /// <summary>The groups a model on this computer gets from the start of a request.</summary>
    public static IReadOnlyList<string> AtStart { get; } = [Editing];
}
