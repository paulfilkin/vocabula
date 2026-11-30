using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using Vocabula.Resources;

namespace Vocabula.Ui;

/// <summary>
/// The shortcuts in use (TDD 4.4, #39): the table's defaults with the person's changes (<see cref="AppSettings.Shortcuts"/>).
/// Every key handler asks <see cref="Matches"/>; tooltips and screen readers' accelerator keys come from
/// <see cref="Show"/>, which puts them right again after a change.
/// </summary>
public static class Shortcuts
{
    private static Dictionary<string, Shortcut?> _map = ShortcutTable.Resolve(null);

    /// <summary>Elements showing a shortcut, held weakly (an editor's buttons go with the editor), with what puts
    /// their tooltip right.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, Action> Shown = new();

    /// <summary>The shortcuts changed (Settings › Keyboard shortcuts, OK).</summary>
    public static event Action? Changed;

    /// <summary>While Settings records a shortcut, no key does what it is set to.</summary>
    public static bool Recording { get; set; }

    /// <summary>A copy of every command's shortcut, for Settings to change.</summary>
    public static Dictionary<string, Shortcut?> Current => new(_map);

    /// <summary>Takes the shortcuts from the settings, and puts every tooltip and accelerator key right.</summary>
    public static void Load(IReadOnlyDictionary<string, string>? overrides)
    {
        _map = ShortcutTable.Resolve(overrides);
        foreach (var (_, apply) in Shown.ToList()) apply();
        Changed?.Invoke();
    }

    public static Shortcut? Of(string id) => _map.TryGetValue(id, out var s) ? s : null;

    /// <summary>The key pressed, with Alt's keys (which arrive as System) and keys an input method took.</summary>
    public static Key KeyOf(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey,
        Key.ImeProcessed => e.ImeProcessedKey,
        _ => e.Key,
    };

    /// <summary>Whether the key pressed is the command's shortcut.</summary>
    public static bool Matches(string id, KeyEventArgs e) =>
        !Recording && Of(id) is { } s && s.Is(KeyOf(e), Keyboard.Modifiers);

    /// <summary>
    /// Runs the first command whose shortcut was pressed, from <paramref name="commands"/> (ids with their actions), and
    /// marks the key handled.  For a scope's KeyDown handler.
    /// </summary>
    public static void Run(KeyEventArgs e, IEnumerable<(string Id, Action Action)> commands)
    {
        if (e.Handled) return;
        foreach (var (id, action) in commands)
        {
            if (!Matches(id, e)) continue;
            e.Handled = true;
            action();
            return;
        }
    }

    /// <summary>Where a scope's shortcuts work, in the interface's language.</summary>
    public static string ScopeName(ShortcutScope scope) => scope switch
    {
        ShortcutScope.Window => Strings.Kb_ScopeWindow,
        ShortcutScope.Termbases => Strings.Kb_ScopeTermbases,
        ShortcutScope.TermsList => Strings.Kb_ScopeTermsList,
        ShortcutScope.Editor => Strings.Kb_ScopeEditor,
        ShortcutScope.Extract => Strings.Kb_ScopeExtract,
        ShortcutScope.Convert => Strings.Kb_ScopeConvert,
        _ => Strings.Kb_ScopeHelp,
    };

    /// <summary>The command's name in the interface's language.</summary>
    public static string NameOf(ShortcutCommand command) =>
        Strings.ResourceManager.GetString(command.NameKey, Strings.Culture) ?? command.Id;

    /// <summary>A shortcut in the interface's words: "Strg+Umschalt+L" in German.</summary>
    public static string Display(Shortcut s)
    {
        var parts = new List<string>();
        if (s.Modifiers.HasFlag(ModifierKeys.Control)) parts.Add(Strings.Key_Ctrl);
        if (s.Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add(Strings.Key_Shift);
        if (s.Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add(Strings.Key_Alt);
        parts.Add(KeyName(Shortcut.Normal(s.Key)));
        return string.Join("+", parts);
    }

    /// <summary>The command's shortcut in the interface's words, or "none".</summary>
    public static string Display(string id) => Of(id) is { } s ? Display(s) : Strings.Kb_None;

    private static string KeyName(Key key) => key switch
    {
        Key.Delete => Strings.Key_Del,
        Key.Insert => Strings.Key_Ins,
        Key.Escape => Strings.Key_Esc,
        Key.Left => Strings.Key_Left,
        Key.Right => Strings.Key_Right,
        Key.Up => Strings.Key_Up,
        Key.Down => Strings.Key_Down,
        Key.Home => Strings.Key_Home,
        Key.End => Strings.Key_End,
        Key.PageUp => Strings.Key_PageUp,
        Key.PageDown => Strings.Key_PageDown,
        Key.Back => Strings.Key_Backspace,
        Key.OemPlus => Strings.Key_Plus,
        Key.OemMinus => Strings.Key_Minus,
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.A and <= Key.Z => key.ToString(),
        >= Key.F1 and <= Key.F24 => key.ToString(),
        // Punctuation: the character the key types on the keyboard layout in use.
        _ => CharOf(key) ?? key.ToString(),
    };

    private static string? CharOf(Key key)
    {
        var c = MapVirtualKey((uint)KeyInterop.VirtualKeyFromKey(key), 2) & 0x7FFF;
        return c is > 32 ? ((char)c).ToString() : null;
    }

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static extern uint MapVirtualKey(uint code, uint mapType);

    /// <summary>A tooltip with the command's shortcut after it, "New entry (Ctrl+N)"; just the text without one.
    /// <paramref name="keyFormat"/> words the key ("{0} in the list").</summary>
    public static string Tip(string text, string id, string? keyFormat = null)
    {
        if (Of(id) is not { } s) return text;
        var key = keyFormat is null ? Display(s) : string.Format(keyFormat, Display(s));
        return string.Format(Strings.Key_Tip, text, key);
    }

    /// <summary>
    /// Gives an element its tooltip with the command's shortcut, and the shortcut to screen readers as its accelerator
    /// key, now and after every change.  The element's name stays as it is.
    /// </summary>
    public static T Show<T>(T element, string id, string text, string? keyFormat = null) where T : FrameworkElement
    {
        void Apply()
        {
            element.ToolTip = Tip(text, id, keyFormat);
            AutomationProperties.SetAcceleratorKey(element, Of(id) is { } s ? Display(s) : "");
        }
        Apply();
        Shown.AddOrUpdate(element, Apply);
        return element;
    }
}
