namespace Vocabula.Ui;

/// <summary>
/// The termbase chosen in the Termbases panel, which the Terms and Termbase details panels follow (TDD 4): one open
/// termbase, "All open termbases", or none when nothing is open.  The choice is remembered in the settings.
/// </summary>
public sealed class TermbaseSelection
{
    private readonly OpenTermbases _termbases;
    private readonly AppSettings _settings;

    /// <summary>What the settings remember when "All open termbases" is chosen.</summary>
    private const string AllKey = "*";

    public TermbaseSelection(OpenTermbases termbases, AppSettings settings)
    {
        _termbases = termbases;
        _settings = settings;
        // A changed definition (languages, fields, name): the panels following the selection draw it again.
        termbases.DefinitionChanged += t => { if (IsAll || t == Current) Changed?.Invoke(); };
        termbases.Items.CollectionChanged += (_, e) =>
        {
            // A termbase just opened is the one to browse; one that closed (or was saved as .ttb) gives way.
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add && e.NewItems?[0] is OpenTermbase added)
                Select(added);
            else if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Replace && e.NewItems?[0] is OpenTermbase replaced)
                Select(replaced);
            else Check();
        };
    }

    /// <summary>The termbase chosen, or null for "All open termbases" or when none is open.</summary>
    public OpenTermbase? Current { get; private set; }

    /// <summary>True when "All open termbases" is chosen.</summary>
    public bool IsAll { get; private set; }

    /// <summary>The selection changed (another termbase, "All open termbases", or none).</summary>
    public event Action? Changed;

    public void Select(OpenTermbase termbase)
    {
        if (!_termbases.Items.Contains(termbase)) return;
        Set(termbase, all: false);
    }

    /// <summary>Chooses "All open termbases", which needs more than one open.</summary>
    public void SelectAll()
    {
        if (_termbases.Items.Count > 1) Set(null, all: true);
    }

    /// <summary>
    /// The remembered choice once the termbases of the last session are open, or the first termbase: at start-up,
    /// termbases open one after another, and each would otherwise take the selection in turn.
    /// </summary>
    public void Restore()
    {
        var saved = _settings.BrowseTermbase;
        if (saved == AllKey && _termbases.Items.Count > 1) Set(null, all: true);
        else if (_termbases.Items.FirstOrDefault(t => string.Equals(t.Path, saved, StringComparison.OrdinalIgnoreCase)) is { } t) Set(t, all: false);
        else Check();
    }

    /// <summary>After termbases close: keep what is chosen if it can be, otherwise the first termbase or nothing.</summary>
    private void Check()
    {
        if (IsAll && _termbases.Items.Count > 1) { Changed?.Invoke(); return; }
        if (!IsAll && Current is { } c && _termbases.Items.Contains(c)) return;
        Set(_termbases.Items.FirstOrDefault(), all: false);
    }

    private void Set(OpenTermbase? termbase, bool all)
    {
        if (Current == termbase && IsAll == all) return;
        Current = termbase;
        IsAll = all;
        if (all) _settings.BrowseTermbase = AllKey;
        else if (termbase is not null) _settings.BrowseTermbase = termbase.Path;
        Changed?.Invoke();
    }
}
