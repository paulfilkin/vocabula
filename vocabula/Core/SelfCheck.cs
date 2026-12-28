using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Storage;

namespace Vocabula.Core;

/// <summary>
/// <c>Vocabula.exe --check</c> (TDD 8.1, #156): checks that a published vocabula has the files it needs and that they
/// work together, with a termbase of its own in a temporary folder.  Another program runs it and waits for it to end,
/// so it shows nothing: a line for each step goes to the output given, in English, and the result is the exit code.
/// </summary>
public static class SelfCheck
{
    /// <summary>Runs every step.  Returns 0, or 1 when a step fails; the steps after it are not run.</summary>
    public static int Run(TextWriter output) =>
        Run(output, Path.Combine(Path.GetTempPath(), "vocabula-check-" + Guid.NewGuid().ToString("N")));

    /// <summary>
    /// Runs the steps (the check's own, unless a test gives others) in <paramref name="folder"/>, which is made first and
    /// deleted at the end, also after a failure.  Nothing here uses the terminology library: a DLL that is missing or of
    /// the wrong version is found when a step that needs it starts, inside the try, and is reported as that step's failure.
    /// </summary>
    internal static int Run(TextWriter output, string folder, Func<string, IEnumerable<(string Name, Action Do)>>? steps = null)
    {
        var step = "Make a temporary folder";
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var (name, run) in steps is null ? new Steps(folder).All : steps(folder))
            {
                step = name;
                run();
                output.WriteLine($"Passed: {name}");
            }
            return 0;
        }
        catch (Exception ex)
        {
            output.WriteLine($"Failed: {step}: {Describe(ex)}");
            return 1;
        }
        finally
        {
            if (!Delete(folder)) output.WriteLine($"The temporary folder could not be deleted: {folder}");
        }
    }

    /// <summary>The error and the ones behind it on one line: a DLL that can't be loaded is often the innermost.  One whose
    /// message is already in the line is left out.</summary>
    private static string Describe(Exception ex)
    {
        var line = "";
        for (var e = ex; e is not null; e = e.InnerException)
            if (line.Length == 0 || !line.Contains(e.Message, StringComparison.Ordinal))
                line += $"{(line.Length == 0 ? "" : " - ")}{e.GetType().Name}: {e.Message}";
        return line.ReplaceLineEndings(" ");
    }

    /// <summary>Deletes the folder, trying for two seconds: a virus scanner may still be reading a file just written.</summary>
    private static bool Delete(string folder)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 10) return false;
                Thread.Sleep(200);
            }
        }
    }

    /// <summary>
    /// The steps, in a class of their own so that nothing they use is loaded before the try is entered.  Each opens the
    /// files it needs and closes them again.  No field here has a type of the terminology library, which could be
    /// loaded with this class rather than with the first step.
    /// </summary>
    private sealed class Steps(string folder)
    {
        private const string English = "English", German = "German", Term = "printer", Before = "Drucker", After = "Druckgerät", User = "check";

        private readonly string _ttb = Path.Combine(folder, "Check.ttb");
        private readonly string _sdltb = Path.Combine(folder, "Check.sdltb");
        private readonly string _back = Path.Combine(folder, "Back.ttb");
        private readonly string _excel = Path.Combine(folder, "Check.xlsx");
        private int _entry;

        public IEnumerable<(string Name, Action Do)> All =>
        [
            ("Make a .ttb termbase with an entry", Make),
            ("Open the .ttb, change the entry and save it", Change),
            ("Open the .ttb again and read the change", ReadBack),
            ("Search for a term", Search),
            ("Save the termbase as .sdltb", SaveAsSdltb),
            ("Open the .sdltb and read the entry", OpenSdltb),
            ("Write the termbase to an Excel file", WriteExcel),
        ];

        private void Make()
        {
            var definition = new TermbaseDefinition { Name = "Check" };
            definition.Languages.Add(new IndexDefinition(English, "EN-GB"));
            definition.Languages.Add(new IndexDefinition(German, "DE-DE"));
            using var termbase = TtbTermbase.Create(_ttb, definition);
            var entry = Entry.New();
            entry.AddLanguage(English, "EN-GB").AddTerm(Term);
            entry.AddLanguage(German, "DE-DE").AddTerm(Before);
            _entry = termbase.AddEntry(entry, User);
        }

        private void Change()
        {
            using var termbase = TtbTermbase.Open(_ttb);
            var entry = termbase.GetEntry(_entry)!;
            entry.Language(German)!.Terms.Single().Text = After;
            termbase.UpdateEntry(entry, User);
        }

        private void ReadBack()
        {
            using var termbase = TtbTermbase.Open(_ttb);
            Expect(HasChange(termbase), "the change is not in the file");
        }

        private void Search()
        {
            using var termbase = TtbTermbase.Open(_ttb);
            // One search of the browse list and one of the full-text index, which SQLite itself does.
            var index = termbase.FindIndex(English, "EN-GB")!.Id;
            foreach (var mode in new[] { SearchMode.Normal, SearchMode.FullText })
                Expect(termbase.Search(new SearchQuery(Term, index) { Mode = mode }) is [var hit] && hit.EntryId == _entry, $"the {mode} search does not find the entry");
        }

        private void SaveAsSdltb()
        {
            using var termbase = TtbTermbase.Open(_ttb);
            termbase.ExportSdltb(_sdltb);
        }

        private void OpenSdltb()
        {
            // As vocabula opens an .sdltb: converted to a .ttb, which is then opened.
            TtbTermbase.ImportSdltb(_sdltb, _back);
            using var termbase = TtbTermbase.Open(_back);
            Expect(HasChange(termbase), "the entry is not in the .sdltb as it was saved");
        }

        private void WriteExcel()
        {
            using var termbase = TtbTermbase.Open(_ttb);
            Spreadsheet.Write(termbase, _excel, new SheetWriteOptions());
            Expect(SheetTable.Read(_excel).Rows is [var row] && row.Contains(Term) && row.Contains(After), "the entry is not in the Excel file");
        }

        private bool HasChange(TtbTermbase termbase) =>
            termbase.EntryIds().Count == 1 && termbase.GetEntry(_entry)?.Language(German)?.Terms.Select(t => t.Text).SequenceEqual([After]) == true;

        private static void Expect(bool met, string otherwise)
        {
            if (!met) throw new InvalidOperationException(otherwise);
        }
    }
}
