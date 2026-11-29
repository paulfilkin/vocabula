using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;

namespace Vocabula.Ui;

/// <summary>
/// "--a11y-report file.txt" (TDD 6.4, #29): a self-check of what screen readers are given.  Walks the automation tree
/// of the main window and of every Settings page, the same tree Narrator and NVDA read, and lists each element with its
/// type and name; then follows the Tab key through each window and lists the order.  Flags controls without a name and
/// controls named after a type (an item with no text of its own, read out as "ListItem { Text = … }").  The report is
/// for the developer, in English, like the log.  It checks names and order only: what a screen reader says aloud, and
/// whether a person can use the window, still need the hand checks in the build progress note.
/// </summary>
public static partial class AccessibilityReport
{
    /// <summary>Control types a person acts on: each needs a name of its own.</summary>
    private static readonly HashSet<AutomationControlType> Interactive =
    [
        AutomationControlType.Button, AutomationControlType.CheckBox, AutomationControlType.ComboBox,
        AutomationControlType.Edit, AutomationControlType.Hyperlink, AutomationControlType.ListItem,
        AutomationControlType.List, AutomationControlType.MenuItem, AutomationControlType.RadioButton,
        AutomationControlType.Slider, AutomationControlType.SplitButton, AutomationControlType.Tab,
        AutomationControlType.TabItem, AutomationControlType.Tree, AutomationControlType.TreeItem,
        AutomationControlType.DataItem, AutomationControlType.Document,
    ];

    /// <summary>Most Tab presses followed in one window before giving up.</summary>
    private const int MaxTabStops = 400;

    /// <summary>A name made from a type: a record's text ("ListItem { Text = … }") or a full type name.</summary>
    [GeneratedRegex(@"^\w+ \{ .* = |^(System|Vocabula)\.[\w.]+$")]
    private static partial Regex TypeName();

    /// <summary>Writes the report for the main window and the Settings window's pages.</summary>
    public static void Write(Window main, string path)
    {
        var report = new StringBuilder();
        var problems = new List<string>();
        report.AppendLine("vocabula accessibility report");
        report.AppendLine($"Version {MainWindow.Version}, {DateTime.Now:yyyy-MM-dd HH:mm}, language {LanguageManager.Culture.Name}, high contrast {ThemeManager.IsHighContrast}.");
        report.AppendLine();

        Section(report, problems, "Main window", main);

        var settings = new SettingsWindow(new AppSettings { ReadOnly = true }) { Owner = main, ShowActivated = true, ShowInTaskbar = false };
        settings.Show();
        try
        {
            for (var page = 0; page < settings.PageCount; page++)
            {
                settings.SelectPage(page);
                settings.UpdateLayout();
                Section(report, problems, $"Settings, page {page + 1} ({settings.PageTitle})", settings);
            }
        }
        finally
        {
            settings.Close();
        }

        // New termbase (#50), from the multilingual template with the first field of each level open.
        if (main is MainWindow mainWindow && main is not TermbaseDefinitionWindow)
        {
            var definition = (TermbaseDefinitionWindow)mainWindow.DefinitionWindowForCheck("multilingual");
            definition.ShowActivated = true;
            definition.Show();
            try
            {
                Section(report, problems, "New termbase", definition);
            }
            finally
            {
                definition.Close();
            }
        }

        var head = new StringBuilder();
        head.AppendLine(problems.Count == 0 ? "No problems found." : $"{problems.Count} problem(s):");
        foreach (var p in problems) head.AppendLine("  " + p);
        head.AppendLine();
        report.Insert(report.ToString().IndexOf(Environment.NewLine + Environment.NewLine, StringComparison.Ordinal) + 2 * Environment.NewLine.Length, head.ToString());

        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, report.ToString(), new UTF8Encoding(false));
    }

    private static void Section(StringBuilder report, List<string> problems, string title, Window window)
    {
        window.UpdateLayout();
        report.AppendLine($"== {title}: the automation tree ==");
        if (UIElementAutomationPeer.CreatePeerForElement(window) is { } root) Walk(report, problems, title, root, 0);
        report.AppendLine();
        report.AppendLine($"== {title}: the Tab order ==");
        TabOrder(report, window);
        report.AppendLine();
    }

    private static void Walk(StringBuilder report, List<string> problems, string where, AutomationPeer peer, int depth)
    {
        var type = peer.GetAutomationControlType();
        var name = peer.GetName() ?? "";
        var flags = new List<string>();
        // The page areas of WPF's scroll bars have no name and take no focus; the arrows at either end are named.
        var inScrollBar = peer.GetParent()?.GetAutomationControlType() == AutomationControlType.ScrollBar;
        if (Interactive.Contains(type) && !peer.IsOffscreen() && !inScrollBar)
        {
            if (name.Trim().Length == 0 && peer.GetLabeledBy() is null) flags.Add("NO NAME");
            if (TypeName().IsMatch(name)) flags.Add("NAMED AFTER A TYPE");
        }
        var line = $"{new string(' ', depth * 2)}{type} \"{Short(name)}\"";
        if (peer.IsKeyboardFocusable()) line += " [focusable]";
        if (!peer.IsEnabled()) line += " [disabled]";
        if (peer.IsOffscreen()) line += " [off screen]";
        if (flags.Count > 0)
        {
            line += "  <-- " + string.Join(", ", flags);
            problems.Add($"{where}: {type} \"{Short(name)}\" ({peer.GetClassName()}): {string.Join(", ", flags).ToLowerInvariant()}");
        }
        report.AppendLine(line);
        foreach (var child in peer.GetChildren() ?? []) Walk(report, problems, where, child, depth + 1);
    }

    /// <summary>Presses Tab from the first stop until focus comes back round, listing each stop.</summary>
    private static void TabOrder(StringBuilder report, Window window)
    {
        window.Activate();
        window.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        var first = Keyboard.FocusedElement;
        if (first is null)
        {
            report.AppendLine("(nothing took focus: the window may not be active)");
            return;
        }
        var seen = new HashSet<IInputElement>();
        var current = first;
        for (var stop = 1; stop <= MaxTabStops && current is not null && seen.Add(current); stop++)
        {
            report.AppendLine($"{stop,3}. {Describe(current)}");
            var next = new TraversalRequest(FocusNavigationDirection.Next);
            if (current is UIElement u) u.MoveFocus(next);
            else if (current is ContentElement c) c.MoveFocus(next);
            if (Keyboard.FocusedElement == current) break;
            current = Keyboard.FocusedElement;
        }
    }

    private static string Describe(IInputElement element)
    {
        var peer = element switch
        {
            UIElement u => UIElementAutomationPeer.CreatePeerForElement(u),
            ContentElement c => ContentElementAutomationPeer.CreatePeerForElement(c),
            _ => null,
        };
        var type = peer?.GetAutomationControlType().ToString() ?? element.GetType().Name;
        return $"{type} \"{Short(peer?.GetName() ?? "")}\" ({element.GetType().Name})";
    }

    private static string Short(string s)
    {
        s = s.ReplaceLineEndings(" ");
        return s.Length <= 80 ? s : s[..77] + "...";
    }
}
