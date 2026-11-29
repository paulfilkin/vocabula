using System.Xml.Linq;
using Vocabula.Terminology.Model;

namespace Vocabula.Terminology.Storage;

/// <summary>A language as stored, renamed: its name and code before and after.</summary>
public sealed record LanguageRename(string OldName, string OldLocale, string NewName, string NewLocale);

/// <summary>
/// A picklist value entries use, changed: renamed or replaced by another value (<see cref="NewValue"/>), or taken out
/// of the entries with its field (null).  Field names are as stored, before any rename.
/// </summary>
public sealed record ValueChange(string Field, string OldValue, string? NewValue);

/// <summary>
/// What a definition change means for the entries (#57): renames and removals of what entries use, which a changed
/// definition alone can't say (a renamed field looks like one removed and another added).  Names are as stored before
/// the change.  <see cref="TtbTermbase.UpdateDefinition(Definition.TermbaseDefinition, DefinitionChanges?, string?)"/>
/// rewrites the entries by it; anything entries use that it doesn't cover is still refused.
/// </summary>
public sealed class DefinitionChanges
{
    public List<LanguageRename> LanguageRenames { get; } = [];

    /// <summary>Fields renamed, old name to new.</summary>
    public Dictionary<string, string> FieldRenames { get; } = new(StringComparer.Ordinal);

    public List<ValueChange> Values { get; } = [];

    /// <summary>Languages (by name) removed with their terms.</summary>
    public HashSet<string> RemovedLanguages { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Fields removed from every entry.</summary>
    public HashSet<string> RemovedFields { get; } = new(StringComparer.Ordinal);

    /// <summary>Fields removed from one place (entry, language, term or inside another field) where entries use them.</summary>
    public HashSet<(string Field, DefinitionUsage.Place Place)> RemovedPlaces { get; } = [];

    public bool IsEmpty =>
        LanguageRenames.Count == 0 && FieldRenames.Count == 0 && Values.Count == 0
        && RemovedLanguages.Count == 0 && RemovedFields.Count == 0 && RemovedPlaces.Count == 0;
}

/// <summary>What a definition change does to the entries, one line per change, for a preview (codes, worded by the interface).</summary>
public enum EffectKind
{
    /// <summary>A language renamed: <see cref="DefinitionEffect.Name"/> to <see cref="DefinitionEffect.To"/>.</summary>
    RenameLanguage,
    /// <summary>A language removed: its terms go from the entries.</summary>
    RemoveLanguage,
    /// <summary>Entries whose only terms were in removed languages: they are deleted.</summary>
    EntriesDeleted,
    RenameField,
    RemoveField,
    /// <summary>A field removed from one place (<see cref="DefinitionEffect.Place"/>).</summary>
    RemoveFieldAt,
    /// <summary>A picklist value renamed or replaced by another (<see cref="DefinitionEffect.Field"/>, <see cref="DefinitionEffect.Name"/> to <see cref="DefinitionEffect.To"/>).</summary>
    ChangeValue,
    /// <summary>A picklist value taken out: the field goes from the entries that have it.</summary>
    ClearValue,
}

/// <summary>One line of a preview: what changes and how many entries it touches.</summary>
public sealed record DefinitionEffect(EffectKind Kind, string Name, int Entries, string? To = null, string? Field = null, DefinitionUsage.Place? Place = null);

/// <summary>
/// Rewrites one entry by a <see cref="DefinitionChanges"/>: removals first, then picklist values, field renames and
/// language renames (with cross-references to terms of a renamed language following it).  Works on the full MultiTerm
/// XML; the caller saves the entry, which rebuilds its term and field index rows.
/// </summary>
public static class EntryRewrite
{
    /// <summary>Changes the entry; true when anything changed.</summary>
    public static bool Apply(Entry entry, DefinitionChanges changes)
    {
        var changed = false;
        var xml = entry.Xml;

        foreach (var lg in xml.Elements("languageGrp").ToList())
            if (changes.RemovedLanguages.Contains(new LanguageGroup(lg).IndexName)) { lg.Remove(); changed = true; }

        foreach (var group in FieldGroups(xml).ToList())
        {
            var type = TypeOf(group);
            if (changes.RemovedFields.Contains(type) || changes.RemovedPlaces.Contains((type, PlaceOf(group))))
            {
                group.Remove();
                changed = true;
            }
        }

        foreach (var change in changes.Values)
            foreach (var group in FieldGroups(xml).Where(g => TypeOf(g) == change.Field && Descrip(g)!.Value == change.OldValue).ToList())
            {
                if (change.NewValue is null) group.Remove();
                else
                {
                    var d = Descrip(group)!;
                    d.Nodes().Remove();
                    d.Add(change.NewValue);
                }
                changed = true;
            }

        if (changes.FieldRenames.Count > 0)
            foreach (var group in FieldGroups(xml))
                if (changes.FieldRenames.TryGetValue(TypeOf(group), out var to))
                {
                    Descrip(group)!.SetAttributeValue("type", to);
                    changed = true;
                }

        foreach (var rename in changes.LanguageRenames)
        {
            foreach (var language in xml.Elements("languageGrp").Select(lg => lg.Element("language")).OfType<XElement>()
                         .Where(l => string.Equals((string?)l.Attribute("type"), rename.OldName, StringComparison.OrdinalIgnoreCase)))
            {
                language.SetAttributeValue("type", rename.NewName);
                language.SetAttributeValue("lang", rename.NewLocale);
                changed = true;
            }
            // Links to terms ("Index:term") follow the language's new name.
            if (rename.NewName != rename.OldName)
                foreach (var link in xml.Descendants("xref").Select(x => x.Attribute("Tlink")).OfType<XAttribute>())
                {
                    var colon = link.Value.IndexOf(':');
                    if (colon > 0 && string.Equals(link.Value[..colon], rename.OldName, StringComparison.OrdinalIgnoreCase))
                    {
                        link.Value = rename.NewName + link.Value[colon..];
                        changed = true;
                    }
                }
        }
        return changed;
    }

    /// <summary>Whether the entry has a term with text in any language.</summary>
    public static bool HasTerms(Entry entry) => entry.Languages.Any(l => l.Terms.Any(t => t.Text.Trim().Length > 0));

    private static IEnumerable<XElement> FieldGroups(XElement entry) =>
        entry.Descendants("descripGrp").Where(g => Descrip(g) is not null);

    private static XElement? Descrip(XElement group) => group.Element("descrip");

    private static string TypeOf(XElement group) => (string?)Descrip(group)?.Attribute("type") ?? "";

    /// <summary>Where a field is: in the entry, a language, a term, or inside another field.</summary>
    private static DefinitionUsage.Place PlaceOf(XElement group) => group.Parent?.Name.LocalName switch
    {
        "conceptGrp" => DefinitionUsage.Place.Entry,
        "languageGrp" => DefinitionUsage.Place.Language,
        "termGrp" => DefinitionUsage.Place.Term,
        _ => DefinitionUsage.Place.SubField,
    };
}
