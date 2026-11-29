using System.Globalization;
using Vocabula.Resources;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Languages;

namespace Vocabula.Ui;

/// <summary>
/// The starting points for a new termbase (TDD 9.2, #50): empty, a bilingual glossary, a multilingual termbase with
/// definitions, or a copy of an open termbase's definition.  The templates are vocabula's own; their field names and
/// picklist values are in the interface language, since they become the termbase's own names.
/// </summary>
public static class TermbaseTemplates
{
    /// <summary>Where a new termbase starts: no fields, a glossary, a multilingual set, another termbase, or a definition file (.xdt, #81).</summary>
    public enum Start { Empty, Glossary, Multilingual, Copy, File }

    /// <summary>The language a new termbase starts with: the person's own, from Windows' regional settings.</summary>
    public static IndexDefinition OwnLanguage()
    {
        var culture = CultureInfo.CurrentCulture;
        if (culture.IsNeutralCulture || culture.Name.Length == 0) culture = CultureInfo.GetCultureInfo("en-GB");
        return Language(culture);
    }

    /// <summary>A language as a termbase names it: its English name, as termbases usually have, and its code.</summary>
    public static IndexDefinition Language(CultureInfo culture) => new(culture.EnglishName, MultiTermLocales.ToCode(culture));

    public static TermbaseDefinition Make(Start start)
    {
        var def = new TermbaseDefinition();
        def.Languages.Add(OwnLanguage());
        switch (start)
        {
            case Start.Glossary:
                Add(def, def.Structure, Strings.Tpl_Subject);
                Add(def, def.Structure, Strings.Tpl_Note);
                Add(def, def.TermLevel!, Strings.Tpl_Status, FieldType.Picklist, multiple: false, Strings.Tpl_Preferred, Strings.Tpl_Admitted, Strings.Tpl_Forbidden);
                break;
            case Start.Multilingual:
                Add(def, def.Structure, Strings.Tpl_Subject);
                Add(def, def.Structure, Strings.Tpl_Note);
                Add(def, def.Structure, Strings.Tpl_Image, FieldType.Multimedia);
                Add(def, def.IndexLevel!, Strings.Tpl_Definition, multiple: false);
                Add(def, def.IndexLevel!, Strings.Tpl_Source);
                Add(def, def.TermLevel!, Strings.Tpl_Status, FieldType.Picklist, multiple: false, Strings.Tpl_Preferred, Strings.Tpl_Admitted, Strings.Tpl_Forbidden);
                Add(def, def.TermLevel!, Strings.Tpl_PartOfSpeech, FieldType.Picklist, multiple: false, Strings.Tpl_Noun, Strings.Tpl_Verb, Strings.Tpl_Adjective, Strings.Tpl_Adverb, Strings.Tpl_Other);
                Add(def, def.TermLevel!, Strings.Tpl_Context);
                Add(def, def.TermLevel!, Strings.Tpl_Note);
                break;
        }
        return def;
    }

    /// <summary>A copy of an open termbase's definition, to start a new termbase from.</summary>
    public static TermbaseDefinition CopyOf(TermbaseDefinition source)
    {
        var def = source.Clone();
        def.Option = 3;
        return def;
    }

    /// <summary>Places a field at a level, defining it first if the termbase doesn't have it yet.</summary>
    private static void Add(TermbaseDefinition def, StructureNode level, string name, FieldType type = FieldType.Text, bool multiple = true, params string[] values)
    {
        if (def.Field(name) is null)
        {
            var field = new FieldDefinition { Name = name, Type = type };
            field.Picklist.AddRange(values);
            def.Fields.Add(field);
        }
        // Fields go before the language or term level below them, as termbases order them.
        var node = new StructureNode { Name = name, Level = StructureLevel.Field, Multiple = multiple };
        var below = level.Children.FindIndex(c => c.Level != StructureLevel.Field);
        if (below < 0) level.Children.Add(node);
        else level.Children.Insert(below, node);
    }
}
