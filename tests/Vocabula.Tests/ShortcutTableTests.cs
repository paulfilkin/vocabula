using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Xml.Linq;
using Vocabula.Ui;

namespace Vocabula.Tests;

/// <summary>The keyboard shortcuts' table (vocabula/Ui/ShortcutTable.cs, TDD 4.4): defaults, reading and writing,
/// fixed keys and conflicts.</summary>
public sealed class ShortcutTableTests
{
    [Fact]
    public void Shortcuts_read_back_what_they_write()
    {
        foreach (var command in ShortcutTable.Commands.Where(c => c.Default is not null))
            Assert.Equal(command.Default, Shortcut.Parse(command.Default!.Value.ToString()));
        Assert.Equal(new Shortcut(Key.L, ModifierKeys.Control | ModifierKeys.Shift), Shortcut.Parse("ctrl+shift+l"));
        Assert.Null(Shortcut.Parse("Hyper+L"));
        Assert.Null(Shortcut.Parse("Ctrl+Nothing"));
        Assert.Null(Shortcut.Parse(""));
    }

    [Fact]
    public void The_number_pad_counts_as_the_main_keys()
    {
        var zoomIn = ShortcutTable.Find("Window.ZoomIn")!.Default!.Value;
        Assert.True(zoomIn.Is(Key.Add, ModifierKeys.Control));
        Assert.True(ShortcutTable.Find("Window.ZoomReset")!.Default!.Value.Is(Key.NumPad0, ModifierKeys.Control));
        Assert.False(zoomIn.Is(Key.Add, ModifierKeys.Control | ModifierKeys.Shift));
    }

    [Fact]
    public void Ids_are_unique_and_defaults_do_not_clash()
    {
        Assert.Equal(ShortcutTable.Commands.Count, ShortcutTable.Commands.Select(c => c.Id).Distinct().Count());
        var map = ShortcutTable.Resolve(null);
        foreach (var command in ShortcutTable.Commands.Where(c => c.Default is not null))
            Assert.Empty(ShortcutTable.Conflicts(command.Id, command.Default!.Value, map));
    }

    /// <summary>Every default may be chosen, except Esc for leaving the editor, which only Reset gives back.</summary>
    [Fact]
    public void Defaults_are_allowed_keys()
    {
        var refused = ShortcutTable.Commands
            .Where(c => c.Default is { } d && ShortcutTable.Check(d) != ShortcutProblem.None)
            .Select(c => c.Id);
        Assert.Equal(["Editor.Cancel"], refused);
    }

    [Theory]
    [InlineData(Key.Tab, ModifierKeys.None)]
    [InlineData(Key.Tab, ModifierKeys.Control)]
    [InlineData(Key.Enter, ModifierKeys.Control)]
    [InlineData(Key.Escape, ModifierKeys.None)]
    [InlineData(Key.Space, ModifierKeys.None)]
    [InlineData(Key.Down, ModifierKeys.None)]
    [InlineData(Key.Left, ModifierKeys.Control)]
    [InlineData(Key.C, ModifierKeys.Control)]
    [InlineData(Key.V, ModifierKeys.Control)]
    [InlineData(Key.F4, ModifierKeys.Alt)]
    [InlineData(Key.F10, ModifierKeys.None)]
    [InlineData(Key.Delete, ModifierKeys.Shift)]
    [InlineData(Key.LeftCtrl, ModifierKeys.Control)]
    [InlineData(Key.K, ModifierKeys.Control | ModifierKeys.Windows)]
    public void Fixed_keys_are_refused(Key key, ModifierKeys modifiers) =>
        Assert.Equal(ShortcutProblem.Fixed, ShortcutTable.Check(new Shortcut(key, modifiers)));

    [Theory]
    [InlineData(Key.K, ModifierKeys.None)]
    [InlineData(Key.K, ModifierKeys.Shift)]
    [InlineData(Key.D5, ModifierKeys.None)]
    [InlineData(Key.OemComma, ModifierKeys.Shift)]
    public void Typing_keys_need_ctrl_or_alt(Key key, ModifierKeys modifiers) =>
        Assert.Equal(ShortcutProblem.NeedsModifier, ShortcutTable.Check(new Shortcut(key, modifiers)));

    [Theory]
    [InlineData(Key.K, ModifierKeys.Control)]
    [InlineData(Key.K, ModifierKeys.Alt)]
    [InlineData(Key.F3, ModifierKeys.None)]
    [InlineData(Key.F5, ModifierKeys.Shift)]
    [InlineData(Key.Insert, ModifierKeys.None)]
    [InlineData(Key.Up, ModifierKeys.Alt)]
    [InlineData(Key.C, ModifierKeys.Control | ModifierKeys.Shift)]
    public void Other_keys_are_allowed(Key key, ModifierKeys modifiers) =>
        Assert.Equal(ShortcutProblem.None, ShortcutTable.Check(new Shortcut(key, modifiers)));

    [Fact]
    public void Conflicts_count_only_where_both_work()
    {
        var map = ShortcutTable.Resolve(null);
        var ctrlN = new Shortcut(Key.N, ModifierKeys.Control);
        // New entry (the workspace) holds Ctrl+N: the editor, inside the workspace, can't have it too.
        Assert.Equal(["Termbases.New"], ShortcutTable.Conflicts("Editor.Save", ctrlN, map).Select(c => c.Id));
        // The terms list and the editor are never active together.
        var del = new Shortcut(Key.Delete, ModifierKeys.None);
        Assert.Empty(ShortcutTable.Conflicts("Editor.Save", del, map));
        // A window-wide command meets every other.
        Assert.Equal(["TermsList.Delete"], ShortcutTable.Conflicts("Window.Settings", del, map).Select(c => c.Id));
    }

    [Fact]
    public void Settings_keep_only_the_changes()
    {
        var map = ShortcutTable.Resolve(null);
        Assert.Empty(ShortcutTable.Overrides(map));
        map["Termbases.Edit"] = new Shortcut(Key.E, ModifierKeys.Control);
        map["TermsList.Delete"] = null;
        var overrides = ShortcutTable.Overrides(map);
        Assert.Equal(new Dictionary<string, string> { ["Termbases.Edit"] = "Ctrl+E", ["TermsList.Delete"] = "" }, overrides);

        var back = ShortcutTable.Resolve(overrides);
        Assert.Equal(new Shortcut(Key.E, ModifierKeys.Control), back["Termbases.Edit"]);
        Assert.Null(back["TermsList.Delete"]);
        // Unknown ids and unreadable shortcuts in the settings are passed over.
        var odd = ShortcutTable.Resolve(new Dictionary<string, string> { ["No.Such"] = "Ctrl+Q", ["Termbases.New"] = "Ctrl+???" });
        Assert.Equal(ShortcutTable.Find("Termbases.New")!.Default, odd["Termbases.New"]);
    }

    private static string Resources([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "vocabula", "Resources", "Strings.resx"));

    [Fact]
    public void Every_command_has_its_name()
    {
        var names = XDocument.Load(Resources()).Root!.Elements("data").Select(d => (string)d.Attribute("name")!).ToHashSet();
        Assert.Empty(ShortcutTable.Commands.Where(c => !names.Contains(c.NameKey)).Select(c => c.NameKey));
    }
}
