using System.Globalization;
using Vocabula.Terminology.Model;

namespace Vocabula.Terminology.Definition;

/// <summary>What is wrong with an entry.  Errors stop it being saved; warnings don't.</summary>
public enum ProblemKind
{
    /// <summary>The entry has no term at all.</summary>
    NoTerms,
    /// <summary>A language group whose language the termbase doesn't have.  {0} the language.</summary>
    UnknownLanguage,
    /// <summary>A term with no text.  {0} the language.</summary>
    EmptyTerm,
    /// <summary>A mandatory field is missing.  {0} the field, {1} where.</summary>
    MissingField,
    /// <summary>A field that may occur once occurs more often.  {0} the field, {1} where.</summary>
    RepeatedField,
    /// <summary>A picklist value that is not in the list.  {0} the field, {1} the value.</summary>
    NotInPicklist,
    /// <summary>A number field whose value is not a number.  {0} the field, {1} the value.</summary>
    NotANumber,
    /// <summary>A date field whose value is not a date.  {0} the field, {1} the value.</summary>
    NotADate,
    /// <summary>A field with no value.  {0} the field.</summary>
    EmptyField,
    /// <summary>Warning: a field the structure doesn't have at this level.  {0} the field, {1} where.</summary>
    FieldNotInStructure,
}

/// <summary>One problem: its kind, whether it stops saving, and the values its message needs.</summary>
public sealed record EntryProblem(ProblemKind Kind, bool IsError, params string[] Values);

/// <summary>
/// Checks an entry against its termbase definition before it is saved: every language is one of the termbase's,
/// every term has text, mandatory fields are there, fields that may occur once occur once, and picklist, number and
/// date values are valid.  A field the structure doesn't have at that level is a warning only, since termbases
/// filled by other programs often have them and must still be editable.
/// </summary>
public static class EntryValidator
{
    /// <summary>The level names used in messages: the entry, a language's name, or "language, term".</summary>
    public const string EntryLevel = "";

    public static List<EntryProblem> Check(Entry entry, TermbaseDefinition def)
    {
        var problems = new List<EntryProblem>();
        var index = def.Structure.Children.FirstOrDefault(c => c.Level == StructureLevel.Index);
        var term = index?.Children.FirstOrDefault(c => c.Level == StructureLevel.Term);

        CheckFields(entry.Fields, def.Structure, def, EntryLevel, problems);

        var anyTerm = false;
        foreach (var lg in entry.Languages)
        {
            if (def.Index(lg.IndexName) is null)
                problems.Add(new EntryProblem(ProblemKind.UnknownLanguage, true, lg.IndexName));
            if (index is not null) CheckFields(lg.Fields, index, def, lg.IndexName, problems);
            foreach (var tg in lg.Terms)
            {
                if (tg.Text.Trim().Length == 0)
                    problems.Add(new EntryProblem(ProblemKind.EmptyTerm, true, lg.IndexName));
                else
                    anyTerm = true;
                if (term is not null) CheckFields(tg.Fields, term, def, $"{lg.IndexName}, {tg.Text}", problems);
            }
        }
        if (!anyTerm) problems.Add(new EntryProblem(ProblemKind.NoTerms, true));
        return problems;
    }

    /// <summary>The fields a level of the structure allows, in structure order.</summary>
    public static IEnumerable<StructureNode> FieldsAt(StructureNode level) => level.Children.Where(c => c.Level == StructureLevel.Field);

    private static void CheckFields(IEnumerable<Field> fields, StructureNode level, TermbaseDefinition def, string where, List<EntryProblem> problems)
    {
        var list = fields.ToList();
        var allowed = FieldsAt(level).ToList();
        foreach (var node in allowed)
        {
            var count = list.Count(f => f.Type == node.Name);
            if (node.Mandatory && count == 0) problems.Add(new EntryProblem(ProblemKind.MissingField, true, node.Name, where));
            if (!node.Multiple && count > 1) problems.Add(new EntryProblem(ProblemKind.RepeatedField, true, node.Name, where));
        }
        foreach (var field in list)
        {
            if (!allowed.Any(n => n.Name == field.Type))
                problems.Add(new EntryProblem(ProblemKind.FieldNotInStructure, false, field.Type, where));
            CheckValue(field, def.Field(field.Type), problems);
            // Sub-fields are checked against the field types only; the structure doesn't place them.
            foreach (var sub in field.SubFields) CheckValue(sub, def.Field(sub.Type), problems);
        }
    }

    private static void CheckValue(Field field, FieldDefinition? fd, List<EntryProblem> problems)
    {
        var value = field.Value.Trim();
        if (fd is null) return;
        if (value.Length == 0 && fd.Type != FieldType.Boolean)
        {
            problems.Add(new EntryProblem(ProblemKind.EmptyField, true, field.Type));
            return;
        }
        switch (fd.Type)
        {
            case FieldType.Picklist when fd.Picklist.Count > 0 && !fd.Picklist.Contains(value, StringComparer.Ordinal):
                problems.Add(new EntryProblem(ProblemKind.NotInPicklist, true, field.Type, value));
                break;
            case FieldType.Number when !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _):
                problems.Add(new EntryProblem(ProblemKind.NotANumber, true, field.Type, value));
                break;
            case FieldType.Date when !FieldValues.TryParseDate(value, out _):
                problems.Add(new EntryProblem(ProblemKind.NotADate, true, field.Type, value));
                break;
        }
    }
}

/// <summary>
/// How typed field values are written in entries, as MultiTerm's editor writes them (#12): a date as
/// <c>yyyy-MM-dd-HH:mm:ss</c>, the date with the time it was set; a yes/no field "√" when ticked, and only "√" counts
/// as ticked.  Reading also accepts a date alone and other common forms, as other programs write them.
/// </summary>
public static class FieldValues
{
    /// <summary>MultiTerm's date form: the date, a hyphen, and the time the value was set.</summary>
    public const string DateFormat = "yyyy-MM-dd'-'HH:mm:ss";
    public const string BooleanTrue = "√";

    public static bool TryParseDate(string text, out DateTime date) =>
        DateTime.TryParseExact(text.Trim(), [DateFormat, "yyyy-MM-dd", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd HH:mm:ss", "dd.MM.yyyy", "dd/MM/yyyy", "MM/dd/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
        || DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    /// <summary>A date chosen now: the day given, with the time of day it is now (or <paramref name="at"/>), as MultiTerm writes it.</summary>
    public static string FormatDate(DateTime date, DateTime? at = null) =>
        (date.Date + (at ?? DateTime.Now).TimeOfDay).ToString(DateFormat, CultureInfo.InvariantCulture);

    /// <summary>Whether a yes/no field is ticked: only "√", as MultiTerm reads it.</summary>
    public static bool IsTrue(string text) => text.Trim() == BooleanTrue;
}
