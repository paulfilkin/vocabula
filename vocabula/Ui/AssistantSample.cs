using System.Text.Json.Nodes;
using Vocabula.Ai;

namespace Vocabula.Ui;

/// <summary>
/// An invented exchange for check pictures of the Assistant (--screenshot with --assistant, #139): a search's list, an MCP
/// server's answer with a part marked for the person, a reply with a numbered list, a question and reply in Arabic, and a card
/// waiting.  Nothing is sent to a model or a server, and nothing is kept.
/// </summary>
internal static class AssistantSample
{
    public static void Fill(AssistantSession session)
    {
        session.Items.Add(new UserMessage("Is \"scanner\" translated consistently in the manual?", "Medical · English to German"));
        session.Items.Add(Step("Search terms", "{ \"text\": \"scanner\" }", "2 hits for scanner", "2 hits"));
        session.Items.Add(new EntryList("2 hits for scanner",
        [
            new EntryRow("t-1a2b3c4d", "Medical", 12, "scanner", "Scanner · Medical"),
            new EntryRow("t-1a2b3c4d", "Medical", 31, "scanner bed", "Scannerliege · Medical"),
        ]));
        const string forPerson = "**Short answer**\n- Preferred term used: 70.0% (14 of 20 segments)\n- Not used: 6 segments\n\n"
            + "**Before you rely on it**\n- Six segments are too few to show a trend.";
        session.Items.Add(Step("Check consistency", "{ \"term\": \"scanner\" }", forPerson + "\nSegment 4: Abtaster\nSegment 9: Abtaster", "Short answer: preferred term used 70.0%"));
        session.Items.Add(new ServerMessage("Example server", [forPerson]));
        session.Items.Add(new AssistantMessage("The other six segments use **Abtaster**. To put them right:\n\n1. Add Abtaster to the entry as a forbidden term.\n\n2. Check the translation again.\n\n3. Correct the segments it lists."));
        // Arabic that begins with an English term, which still reads right to left (#141).
        session.Items.Add(new UserMessage("ما ترجمة scanner المفضلة؟", ""));
        session.Items.Add(new AssistantMessage("scanner تُترجم إلى **Scanner** في 14 من 20 مقطعًا. الخطوات التالية:\n\n1. أضف Abtaster إلى الإدخال كمصطلح محظور.\n2. تحقق من الترجمة مرة أخرى."));
        if (session.Tools().FirstOrDefault(t => t.Name == "update_entries") is { } tool)
            session.Items.Add(ApprovalRequest.Sample(tool, "Add the term Abtaster to entry 12 in Medical.", new JsonObject { ["termbase"] = "t-1a2b3c4d", ["entry"] = 12 }));
    }

    private static ToolActivity Step(string title, string arguments, string result, string summary) =>
        new(title, arguments) { State = ToolActivityState.Done, Result = result, Summary = summary };
}
