using Vocabula.Core;

namespace Vocabula.Tests;

/// <summary>
/// The check of the published program, <c>Vocabula.exe --check</c> (vocabula/Core/SelfCheck.cs, TDD 8.1, #156): what it
/// writes, its exit code, and its folder deleted at the end.  It runs here on the tests' own files; CI runs it on the
/// published program.
/// </summary>
public sealed class SelfCheckTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static string[] Lines(StringWriter output) => output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void Every_step_passes_with_a_line_each_and_the_folder_is_deleted()
    {
        var output = new StringWriter();
        var result = SelfCheck.Run(output, _folder);
        var lines = Lines(output);
        Assert.True(result == 0, output.ToString());
        Assert.Equal(7, lines.Length);
        Assert.All(lines, l => Assert.StartsWith("Passed: ", l));
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public void A_failed_step_ends_the_check_with_its_error_on_one_line()
    {
        var output = new StringWriter();
        var after = false;
        var result = SelfCheck.Run(output, _folder, folder =>
        [
            ("Write a file", () => File.WriteAllText(Path.Combine(folder, "a.txt"), "a")),
            ("Load a DLL", () => throw new TypeInitializationException("Sample", new FileNotFoundException("Could not load it.\r\nIt is not there."))),
            ("Never run", () => after = true),
        ]);
        Assert.Equal(1, result);
        Assert.False(after);
        var lines = Lines(output);
        Assert.Equal(2, lines.Length);
        Assert.Equal("Passed: Write a file", lines[0]);
        Assert.StartsWith("Failed: Load a DLL: TypeInitializationException: ", lines[1]);
        Assert.EndsWith("FileNotFoundException: Could not load it. It is not there.", lines[1]);
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public void An_error_already_in_the_line_is_not_written_again()
    {
        var output = new StringWriter();
        SelfCheck.Run(output, _folder, _ => [("Save", () => throw new InvalidOperationException("It can't be saved: the disk is full.", new IOException("the disk is full.")))]);
        Assert.Equal(["Failed: Save: InvalidOperationException: It can't be saved: the disk is full."], Lines(output));
    }

    [Fact]
    public void A_folder_that_cannot_be_made_is_a_failure()
    {
        Directory.CreateDirectory(_folder);
        var file = Path.Combine(_folder, "file");
        File.WriteAllText(file, "");
        var output = new StringWriter();
        Assert.Equal(1, SelfCheck.Run(output, Path.Combine(file, "check")));
        Assert.StartsWith("Failed: Make a temporary folder: ", Assert.Single(Lines(output)));
    }
}
