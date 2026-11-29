namespace Vocabula.Terminology.Definition;

/// <summary>
/// What can be wrong with a termbase definition before it is created or saved.  The interface words each one from its
/// code (Dp_&lt;code&gt; in the application's resources) and values.
/// </summary>
public enum DefinitionProblemKind
{
    /// <summary>The termbase has no name.</summary>
    NoName,
    /// <summary>The termbase has no languages.</summary>
    NoLanguages,
    /// <summary>Two languages have the same name or code.  {0} the name.</summary>
    LanguageTwice,
    /// <summary>A field has no name.</summary>
    FieldNoName,
    /// <summary>Two fields have the same name.  {0} the name.</summary>
    FieldTwice,
    /// <summary>A picklist field has no values.  {0} the field.</summary>
    PicklistEmpty,
    /// <summary>A picklist has the same value twice.  {0} the field, {1} the value.</summary>
    PicklistValueTwice,
    /// <summary>A name or value holds a character termbases use to separate or quote (| or ').  {0} the name.</summary>
    NameCharacter,
    /// <summary>A field is placed twice at the same place.  {0} the field.</summary>
    PlacedTwice,
    /// <summary>The entry structure places a field the definition doesn't have.  {0} the field.</summary>
    PlacedNotDefined,
}

/// <summary>One problem: its kind and the values its message needs.</summary>
public sealed record DefinitionProblem(DefinitionProblemKind Kind, params string[] Values);

/// <summary>Checks a termbase definition before it is created or saved (TDD 9.2).</summary>
public static class DefinitionCheck
{
    /// <summary>Characters termbases use between values (|, in the schema) and to quote them (', in the field index).</summary>
    private static readonly char[] Reserved = ['|', '\''];

    public static bool HasReservedCharacter(string text) => text.IndexOfAny(Reserved) >= 0;

    public static List<DefinitionProblem> Check(TermbaseDefinition def)
    {
        var problems = new List<DefinitionProblem>();
        if (string.IsNullOrWhiteSpace(def.Name)) problems.Add(new(DefinitionProblemKind.NoName));
        if (def.Languages.Count == 0) problems.Add(new(DefinitionProblemKind.NoLanguages));

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in def.Languages)
        {
            if (!names.Add(l.Name) || !codes.Add(l.Locale)) problems.Add(new(DefinitionProblemKind.LanguageTwice, l.Name));
            if (HasReservedCharacter(l.Name)) problems.Add(new(DefinitionProblemKind.NameCharacter, l.Name));
        }

        var fields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in def.Fields)
        {
            if (string.IsNullOrWhiteSpace(f.Name)) { problems.Add(new(DefinitionProblemKind.FieldNoName)); continue; }
            if (!fields.Add(f.Name)) problems.Add(new(DefinitionProblemKind.FieldTwice, f.Name));
            if (HasReservedCharacter(f.Name)) problems.Add(new(DefinitionProblemKind.NameCharacter, f.Name));
            if (f.Type != FieldType.Picklist) continue;
            if (f.Picklist.Count == 0) problems.Add(new(DefinitionProblemKind.PicklistEmpty, f.Name));
            var values = new HashSet<string>(StringComparer.Ordinal);
            foreach (var v in f.Picklist)
            {
                if (!values.Add(v)) problems.Add(new(DefinitionProblemKind.PicklistValueTwice, f.Name, v));
                if (HasReservedCharacter(v)) problems.Add(new(DefinitionProblemKind.NameCharacter, v));
            }
        }

        void Placed(StructureNode level)
        {
            var here = new HashSet<string>(StringComparer.Ordinal);
            foreach (var child in level.Children)
            {
                if (child.Level == StructureLevel.Field)
                {
                    if (!here.Add(child.Name)) problems.Add(new(DefinitionProblemKind.PlacedTwice, child.Name));
                    if (def.Field(child.Name) is null && !string.IsNullOrWhiteSpace(child.Name))
                        problems.Add(new(DefinitionProblemKind.PlacedNotDefined, child.Name));
                }
                Placed(child);
            }
        }
        Placed(def.Structure);
        return problems;
    }
}
