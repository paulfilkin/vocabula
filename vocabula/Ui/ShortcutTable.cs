using System.Windows.Input;

namespace Vocabula.Ui;

/// <summary>Where a command's shortcut works (TDD 4.4).  Window overlaps every other; the Termbases workspace
/// overlaps the terms list and the editor inside it; the help window overlaps only Window.</summary>
public enum ShortcutScope
{
    Window,
    Termbases,
    TermsList,
    Editor,

    /// <summary>The help window (TDD 11), which overlaps only Window.</summary>
    Help,
    /// <summary>The Extract workspace (#16), which overlaps only Window.</summary>
    Extract,
    /// <summary>The Convert workspace (#19), which overlaps only Window.</summary>
    Convert,
}

/// <summary>A key with its modifiers.  Number-pad Plus, Minus and digits count as the main keyboard's.</summary>
public readonly record struct Shortcut(Key Key, ModifierKeys Modifiers)
{
    /// <summary>Reads the form <see cref="ToString"/> writes ("Ctrl+Shift+L"); null for anything else.</summary>
    public static Shortcut? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = ModifierKeys.None;
        foreach (var part in parts[..^1])
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl": modifiers |= ModifierKeys.Control; break;
                case "shift": modifiers |= ModifierKeys.Shift; break;
                case "alt": modifiers |= ModifierKeys.Alt; break;
                default: return null;
            }
        }
        return Enum.TryParse<Key>(parts[^1], true, out var key) && key != Key.None ? new Shortcut(Normal(key), modifiers) : null;
    }

    /// <summary>The form kept in the settings: "Ctrl+Shift+L", with Key's own names.</summary>
    public override string ToString()
    {
        var text = "";
        if (Modifiers.HasFlag(ModifierKeys.Control)) text += "Ctrl+";
        if (Modifiers.HasFlag(ModifierKeys.Shift)) text += "Shift+";
        if (Modifiers.HasFlag(ModifierKeys.Alt)) text += "Alt+";
        return text + Key;
    }

    /// <summary>The number pad's Plus, Minus and digits as the main keyboard's.</summary>
    public static Key Normal(Key key) => key switch
    {
        Key.Add => Key.OemPlus,
        Key.Subtract => Key.OemMinus,
        >= Key.NumPad0 and <= Key.NumPad9 => Key.D0 + (key - Key.NumPad0),
        _ => key,
    };

    /// <summary>Whether a key pressed with these modifiers is this shortcut.</summary>
    public bool Is(Key key, ModifierKeys modifiers) => Normal(key) == Normal(Key) && modifiers == Modifiers;
}

/// <summary>A command that can have a shortcut: its id, the resource key of its name, where it works, its default.</summary>
public sealed record ShortcutCommand(string Id, string NameKey, ShortcutScope Scope, Shortcut? Default);

/// <summary>Why a shortcut can't be taken (TDD 4.4).</summary>
public enum ShortcutProblem
{
    None,

    /// <summary>A key Windows, screen readers or text boxes rely on.</summary>
    Fixed,

    /// <summary>A key used for typing, without Ctrl or Alt.</summary>
    NeedsModifier,
}

/// <summary>
/// Every command with a shortcut (TDD 4.4, #39): the one place shortcuts are defined.  Every place that handles a key
/// asks for its command's shortcut; the settings keep only those changed from the defaults.  No interface text: names
/// are resource keys, words in the application.
/// </summary>
public static class ShortcutTable
{
    private static Shortcut S(Key key, ModifierKeys modifiers = ModifierKeys.None) => new(key, modifiers);
    private const ModifierKeys Ctrl = ModifierKeys.Control, Shift = ModifierKeys.Shift, Alt = ModifierKeys.Alt;

    public static readonly IReadOnlyList<ShortcutCommand> Commands =
    [
        new("Window.Help", "Kb_Help", ShortcutScope.Window, S(Key.F1)),
        new("Window.Settings", "Kb_Settings", ShortcutScope.Window, S(Key.OemComma, Ctrl)),
        new("Window.Panels", "Kb_Panels", ShortcutScope.Window, S(Key.P, Ctrl | Shift)),
        new("Window.NextPanel", "Kb_NextPanel", ShortcutScope.Window, S(Key.F6)),
        new("Window.PreviousPanel", "Kb_PreviousPanel", ShortcutScope.Window, S(Key.F6, Shift)),
        new("Window.FoldPanel", "Kb_FoldPanel", ShortcutScope.Window, S(Key.OemMinus, Ctrl | Shift)),
        new("Window.ClosePanel", "Kb_ClosePanel", ShortcutScope.Window, S(Key.W, Ctrl | Shift)),
        new("Window.ZoomIn", "Kb_ZoomIn", ShortcutScope.Window, S(Key.OemPlus, Ctrl)),
        new("Window.ZoomOut", "Kb_ZoomOut", ShortcutScope.Window, S(Key.OemMinus, Ctrl)),
        new("Window.ZoomReset", "Kb_ZoomReset", ShortcutScope.Window, S(Key.D0, Ctrl)),
        // The Assistant (TDD 12): shows its panel, open, with the keyboard in its message box.
        new("Window.Assistant", "Kb_Assistant", ShortcutScope.Window, S(Key.A, Ctrl | Shift)),

        new("Termbases.Open", "Kb_Open", ShortcutScope.Termbases, S(Key.O, Ctrl)),
        new("Termbases.NewTermbase", "Kb_NewTermbase", ShortcutScope.Termbases, S(Key.N, Ctrl | Shift)),
        new("Termbases.Search", "Kb_FindTerms", ShortcutScope.Termbases, S(Key.F, Ctrl)),
        new("Termbases.New", "Kb_New", ShortcutScope.Termbases, S(Key.N, Ctrl)),
        new("Termbases.Edit", "Kb_Edit", ShortcutScope.Termbases, S(Key.F2)),
        new("Termbases.Back", "Kb_Back", ShortcutScope.Termbases, S(Key.Left, Alt)),
        new("Termbases.Forward", "Kb_Forward", ShortcutScope.Termbases, S(Key.Right, Alt)),
        new("Termbases.ToggleList", "Kb_ToggleList", ShortcutScope.Termbases, S(Key.L, Ctrl | Shift)),
        new("Termbases.ViewTerms", "Kb_ViewTerms", ShortcutScope.Termbases, null),
        new("Termbases.ViewTermFields", "Kb_ViewTermFields", ShortcutScope.Termbases, null),
        new("Termbases.ViewFull", "Kb_ViewFull", ShortcutScope.Termbases, null),
        new("Termbases.History", "Kb_History", ShortcutScope.Termbases, null),
        new("Termbases.Batch", "Kb_Batch", ShortcutScope.Termbases, null),

        new("TermsList.Delete", "Kb_Delete", ShortcutScope.TermsList, S(Key.Delete)),

        new("Editor.Save", "Kb_Save", ShortcutScope.Editor, S(Key.S, Ctrl)),
        new("Editor.Cancel", "Kb_Cancel", ShortcutScope.Editor, S(Key.Escape)),

        new("Help.Back", "Kb_HelpBack", ShortcutScope.Help, S(Key.Left, Alt)),
        new("Help.Forward", "Kb_HelpForward", ShortcutScope.Help, S(Key.Right, Alt)),

        // The Convert workspace (#19): convert, add files.
        new("Convert.Run", "Kb_ConvertRun", ShortcutScope.Convert, S(Key.F5)),
        new("Convert.Add", "Kb_ConvertAdd", ShortcutScope.Convert, S(Key.O, Ctrl)),
        // The Extract workspace (#16): run, review, ask the model, add.
        new("Extract.Run", "Kb_ExtractRun", ShortcutScope.Extract, S(Key.F5)),
        new("Extract.New", "Kb_ExtractNew", ShortcutScope.Extract, S(Key.N, Ctrl)),
        new("Extract.Open", "Kb_ExtractOpen", ShortcutScope.Extract, S(Key.O, Ctrl)),
        new("Extract.SaveAs", "Kb_ExtractSaveAs", ShortcutScope.Extract, S(Key.S, Ctrl)),
        new("Extract.Accept", "Kb_ExtractAccept", ShortcutScope.Extract, S(Key.A, Alt)),
        new("Extract.Reject", "Kb_ExtractReject", ShortcutScope.Extract, S(Key.R, Alt)),
        new("Extract.RejectStop", "Kb_ExtractRejectStop", ShortcutScope.Extract, S(Key.R, Alt | Shift)),
        new("Extract.RunModel", "Kb_ExtractRunModel", ShortcutScope.Extract, null),
        new("Extract.Edit", "Kb_ExtractEdit", ShortcutScope.Extract, S(Key.F2)),
        new("Extract.Merge", "Kb_ExtractMerge", ShortcutScope.Extract, S(Key.M, Ctrl)),
        new("Extract.Filter", "Kb_ExtractFilter", ShortcutScope.Extract, S(Key.F, Ctrl)),
        new("Extract.AskModel", "Kb_ExtractAskModel", ShortcutScope.Extract, null),
        new("Extract.Definitions", "Kb_ExtractDefinitions", ShortcutScope.Extract, null),
        new("Extract.Add", "Kb_ExtractAdd", ShortcutScope.Extract, null),
    ];

    public static ShortcutCommand? Find(string id) => Commands.FirstOrDefault(c => c.Id == id);

    /// <summary>
    /// Whether a shortcut may be given to a command.  Fixed: Tab, Enter, Esc, Space, the Windows and menu keys, F10,
    /// Alt+F4, Print Screen; arrows, Home, End, Page Up and Down and Backspace except with Alt; Ctrl+A, C, V, X, Y and
    /// Z, Ctrl or Shift with Del or Ins.  A letter, digit or punctuation key needs Ctrl or Alt.  F-keys, Del and Ins
    /// may stand alone.
    /// </summary>
    public static ShortcutProblem Check(Shortcut shortcut)
    {
        var key = Shortcut.Normal(shortcut.Key);
        var m = shortcut.Modifiers;
        if ((m & ModifierKeys.Windows) != 0) return ShortcutProblem.Fixed;
        switch (key)
        {
            case Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt
                or Key.LWin or Key.RWin or Key.Apps or Key.System or Key.Capital or Key.NumLock or Key.Scroll
                or Key.ImeProcessed or Key.DeadCharProcessed or Key.Snapshot or Key.Pause:
            case Key.Tab or Key.Enter or Key.Escape or Key.Space or Key.F10:
                return ShortcutProblem.Fixed;
            case Key.F4 when m.HasFlag(Alt):
                return ShortcutProblem.Fixed;
            case Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown or Key.Back:
                return m.HasFlag(Alt) && !m.HasFlag(Ctrl) ? ShortcutProblem.None : ShortcutProblem.Fixed;
            case Key.A or Key.C or Key.V or Key.X or Key.Y or Key.Z when m == Ctrl:
                return ShortcutProblem.Fixed;
            case Key.Delete or Key.Insert:
                return m.HasFlag(Ctrl) || m.HasFlag(Shift) ? ShortcutProblem.Fixed : ShortcutProblem.None;
            case >= Key.F1 and <= Key.F24:
                return ShortcutProblem.None;
        }
        return (m & (Ctrl | Alt)) == 0 ? ShortcutProblem.NeedsModifier : ShortcutProblem.None;
    }

    /// <summary>Whether two scopes can be active at once, so one key can't serve both.</summary>
    public static bool Overlap(ShortcutScope a, ShortcutScope b) =>
        a == b || a == ShortcutScope.Window || b == ShortcutScope.Window
        || (a == ShortcutScope.Termbases && b is ShortcutScope.TermsList or ShortcutScope.Editor)
        || (b == ShortcutScope.Termbases && a is ShortcutScope.TermsList or ShortcutScope.Editor);

    /// <summary>The other commands already using <paramref name="shortcut"/> where <paramref name="id"/> works.</summary>
    public static IEnumerable<ShortcutCommand> Conflicts(string id, Shortcut shortcut, IReadOnlyDictionary<string, Shortcut?> map)
    {
        var command = Find(id) ?? throw new ArgumentException("No such command.", nameof(id));
        return Commands.Where(c => c.Id != id && Overlap(c.Scope, command.Scope)
            && map.TryGetValue(c.Id, out var s) && s is { } other && other.Is(shortcut.Key, shortcut.Modifiers));
    }

    /// <summary>Every command's shortcut: its default, or what the settings changed it to ("" for none).  Unknown
    /// ids and unreadable shortcuts in the settings are passed over.</summary>
    public static Dictionary<string, Shortcut?> Resolve(IReadOnlyDictionary<string, string>? overrides)
    {
        var map = Commands.ToDictionary(c => c.Id, c => c.Default);
        if (overrides is null) return map;
        foreach (var (id, text) in overrides)
        {
            if (!map.ContainsKey(id)) continue;
            if (string.IsNullOrWhiteSpace(text)) map[id] = null;
            else if (Shortcut.Parse(text) is { } s) map[id] = s;
        }
        return map;
    }

    /// <summary>What the settings keep: the shortcuts that differ from the defaults ("" for none).</summary>
    public static Dictionary<string, string> Overrides(IReadOnlyDictionary<string, Shortcut?> map) =>
        Commands.Where(c => map.TryGetValue(c.Id, out var s) && s != c.Default)
            .ToDictionary(c => c.Id, c => map[c.Id]?.ToString() ?? "");
}
