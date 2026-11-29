using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Vocabula.Terminology.Definition;

namespace Vocabula.Terminology.Storage;

/// <summary>
/// A filter condition's operator, numbered as Trados Studio and MultiTerm store it (<c>operator</c> in a filter's
/// <c>conds</c>; research 8.3).
/// </summary>
public enum FilterOperator
{
    Equals = 0,
    NotEqual = 1,
    Greater = 2,
    Less = 3,
    Between = 4,
    BeginsWith = 5,
    DoesntBeginWith = 6,
    Contains = 7,
    DoesntContain = 8,
    EndsWith = 9,
    IsMissing = 10,
    IsNotMissing = 11,
    HasXRef = 12,
    XRefTo = 13,
    HasSynonyms = 14,
    NoSynonyms = 15,
}

/// <summary>Where a condition looks: the entry, a language or a term (<c>level</c>).</summary>
public enum FilterLevel
{
    Entry = 0,
    Language = 1,
    Term = 2,
}

/// <summary>Which terms a term condition looks at (<c>applyOn</c>).</summary>
public enum FilterTerms
{
    Any = 0,
    /// <summary>The first term of the language.</summary>
    First = 1,
    /// <summary>Terms of a language that has more than one.</summary>
    Synonym = 2,
}

/// <summary>What a condition is about, from its path.</summary>
public enum FilterSubject
{
    Term,
    Field,
    CreatedBy,
    CreatedOn,
    ChangedBy,
    ChangedOn,
    EntryNumber,
}

/// <summary>
/// One condition of a filter (#53), as Trados Studio and MultiTerm store it: the language (<see cref="Index"/>: a
/// language name, <see cref="Source"/>, <see cref="Target"/>, <see cref="AnyIndex"/> or <see cref="EntryLevel"/>), the
/// path (the term, a field, history or the entry number), the level, the operator and its values, whether it joins
/// the condition before it with and (or with or), and which terms it applies to.
/// </summary>
public sealed record FilterCondition(string Index, string Path, FilterLevel Level, FilterOperator Operator, string Value1 = "", string Value2 = "")
{
    public const string Source = "Source";
    public const string Target = "Target";
    public const string AnyIndex = "___Any_index___";
    public const string EntryLevel = "_Entry_Level_";

    public const string TermPath = "tG/t";
    public const string FirstTermPath = "tG/t[1]";
    public const string EntryNumberPath = "c";

    /// <summary>With the condition before it: and (true) or or (false).  Ignored on the first.</summary>
    public bool And { get; init; } = true;

    public FilterTerms Terms { get; init; } = FilterTerms.Any;

    /// <summary>The path of a field's values (<c>dG[d/@type='Status']/d</c>).</summary>
    public static string FieldPath(string field) => $"dG[d/@type='{field}']/d";

    /// <summary>The path of a history value: who or when, created or changed.</summary>
    public static string HistoryPath(bool created, bool date) =>
        $"trG[tr/@type='{(created ? "origination" : "modification")}']/{(date ? "dt" : "tr")}";

    private static readonly Regex FieldPattern = new(@"^dG\[d/@type='([^']+)'\]/d$", RegexOptions.CultureInvariant);

    /// <summary>The field's name, for a field condition.</summary>
    public string? Field => FieldPattern.Match(Path) is { Success: true } m ? m.Groups[1].Value : null;

    public FilterSubject Subject => Path switch
    {
        TermPath or FirstTermPath => FilterSubject.Term,
        EntryNumberPath => FilterSubject.EntryNumber,
        _ when Path == HistoryPath(true, false) => FilterSubject.CreatedBy,
        _ when Path == HistoryPath(true, true) => FilterSubject.CreatedOn,
        _ when Path == HistoryPath(false, false) => FilterSubject.ChangedBy,
        _ when Path == HistoryPath(false, true) => FilterSubject.ChangedOn,
        _ => FilterSubject.Field,
    };

    /// <summary>Whether the condition names a language (not the entry, and not any language).</summary>
    public bool HasLanguage => Index is not (AnyIndex or EntryLevel) && Index.Length > 0;

    /// <summary>Whether the condition has the values its operator needs.</summary>
    public bool IsComplete => Operator switch
    {
        FilterOperator.IsMissing or FilterOperator.IsNotMissing or FilterOperator.HasXRef or FilterOperator.HasSynonyms or FilterOperator.NoSynonyms => true,
        FilterOperator.Between => Value1.Length > 0 && Value2.Length > 0,
        _ => Value1.Length > 0,
    };

    // ---- the common ones ----

    /// <summary>A term in a language: the operator with a value.</summary>
    public static FilterCondition Term(string index, FilterOperator op, string value = "", string value2 = "") =>
        new(index, TermPath, FilterLevel.Language, op, value, value2);

    /// <summary>A field at a level, in a language for the language and term levels.</summary>
    public static FilterCondition OnField(string field, FilterLevel level, string index, FilterOperator op, string value = "", string value2 = "") =>
        new(level == FilterLevel.Entry ? EntryLevel : index, FieldPath(field), level, op, value, value2);
}

/// <summary>A filter saved in a termbase: its catalogue number, name, description and conditions.</summary>
/// <param name="CanRun">False for a filter vocabula can't read the conditions of (one with only MultiTerm's stylesheet).</param>
public sealed record TermbaseFilter(long Id, string Name, string Description, IReadOnlyList<FilterCondition> Conditions, bool CanRun);

/// <summary>
/// A filter's stored form (research 8.2): <c>Output/Object/Paths</c> for MultiTerm's filter editor,
/// <c>Output/Object/conds</c> for Trados Studio, and <c>Output/Filter</c>, a stylesheet MultiTerm runs on each entry.
/// Vocabula reads the conditions and writes all three.
/// </summary>
public static class FilterXml
{
    private const string Xsl = "http://www.w3.org/1999/XSL/Transform";

    /// <summary>The conditions of a stored filter; null when it has none vocabula can read.</summary>
    public static List<FilterCondition>? Read(string body)
    {
        XDocument doc;
        try { doc = XDocument.Parse(body); }
        catch (XmlException) { return null; }
        var conds = doc.Descendants("conds").FirstOrDefault();
        if (conds is null) return null;
        var list = new List<FilterCondition>();
        foreach (var c in conds.Elements("cond"))
        {
            var level = int.TryParse((string?)c.Attribute("level"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : 0;
            var op = int.TryParse((string?)c.Attribute("operator"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var o) ? o : 0;
            var on = int.TryParse((string?)c.Attribute("applyOn"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var a) ? a : 0;
            if (!Enum.IsDefined(typeof(FilterLevel), level) || !Enum.IsDefined(typeof(FilterOperator), op)) return null;
            list.Add(new FilterCondition((string?)c.Attribute("index") ?? "", (string?)c.Attribute("relPath") ?? "", (FilterLevel)level, (FilterOperator)op,
                (string?)c.Attribute("val1") ?? "", (string?)c.Attribute("val2") ?? "")
            {
                And = (string?)c.Attribute("prevConditionAnd") != "0",
                Terms = Enum.IsDefined(typeof(FilterTerms), on) ? (FilterTerms)on : FilterTerms.Any,
            });
        }
        return list;
    }

    /// <summary>The stored form of conditions, for a termbase with this definition (its languages' codes and fields' types).</summary>
    public static string Write(IReadOnlyList<FilterCondition> conditions, TermbaseDefinition definition)
    {
        var paths = new XElement("Paths", new XAttribute("simple", "0"));
        var conds = new XElement("conds");
        var root = new XElement(XName.Get("template", Xsl), new XAttribute("match", "/"));
        var stylesheet = new XElement(XName.Get("stylesheet", Xsl), new XAttribute("version", "1.0"), new XAttribute(XNamespace.Xmlns + "xsl", Xsl),
            new XElement(XName.Get("output", Xsl), new XAttribute("method", "text")), root);
        for (var i = 0; i < conditions.Count; i++)
        {
            var c = conditions[i];
            var type = c.Field is { } f ? definition.Field(f)?.Type ?? FieldType.Text : FieldType.Text;
            paths.Add(EditorCondition(c, type));
            conds.Add(new XElement("cond",
                new XAttribute("index", c.Index), new XAttribute("relPath", c.Path), new XAttribute("level", (int)c.Level),
                new XAttribute("operator", (int)c.Operator), new XAttribute("val1", c.Value1), new XAttribute("val2", c.Value2),
                new XAttribute("prevConditionAnd", c.And || i == 0 ? "1" : "0"), new XAttribute("applyOn", (int)c.Terms)));
            var (select, test) = Stylesheet(c, type, definition);
            var name = "C" + i.ToString(CultureInfo.InvariantCulture);
            root.Add(new XElement(XName.Get("call-template", Xsl), new XAttribute("name", name),
                new XElement(XName.Get("with-param", Xsl), new XAttribute("name", "path"), new XAttribute("select", select))));
            stylesheet.Add(new XElement(XName.Get("template", Xsl), new XAttribute("name", name),
                new XElement(XName.Get("param", Xsl), new XAttribute("name", "path")),
                new XElement(XName.Get("choose", Xsl),
                    new XElement(XName.Get("when", Xsl), new XAttribute("test", test), new XElement(XName.Get("value-of", Xsl), new XAttribute("select", "1"))),
                    new XElement(XName.Get("otherwise", Xsl), new XElement(XName.Get("value-of", Xsl), new XAttribute("select", "0"))))));
        }
        var output = new XElement("Output", new XElement("Object", paths, conds), new XElement("Filter", stylesheet));
        return output.ToString(SaveOptions.DisableFormatting);
    }

    // ---- MultiTerm's filter editor (Paths): partly confirmed (research 8.2) ----

    /// <summary>
    /// The condition as MultiTerm's filter editor keeps it.  <c>prevOp</c>, <c>CondPath</c>, <c>parent</c> and
    /// <c>applyOn</c> follow MultiTerm's own filters; <c>id</c> and <c>selOp</c> are known only for the cases in its
    /// samples (term 10; missing, present and has synonyms) and otherwise a best guess, to be checked against filters
    /// made in MultiTerm.
    /// </summary>
    private static XElement EditorCondition(FilterCondition c, FieldType type)
    {
        var picklist = c.Subject == FilterSubject.Field && type == FieldType.Picklist;
        var language = c.Index switch
        {
            FilterCondition.AnyIndex => "Any index",
            FilterCondition.EntryLevel => "Entry",
            _ => c.Index,
        };
        var name = c.Subject switch
        {
            FilterSubject.Term => "Term",
            FilterSubject.Field => c.Field!,
            FilterSubject.CreatedBy => "Created by",
            FilterSubject.CreatedOn => "Created on",
            FilterSubject.ChangedBy => "Modified by",
            FilterSubject.ChangedOn => "Modified on",
            _ => "Entry number",
        };
        var parent = c.Level switch
        {
            FilterLevel.Entry => name,
            FilterLevel.Term => $"{language}/Term/{name}",
            _ when c.Subject == FilterSubject.Term => $"{language}/Term",
            _ => $"{language}/{name}",
        };
        var selOp = picklist
            ? c.Operator switch { FilterOperator.NotEqual => 1, FilterOperator.IsMissing => 2, FilterOperator.IsNotMissing => 3, _ => 0 }
            : c.Operator switch
            {
                FilterOperator.Equals => 0, FilterOperator.NotEqual => 1, FilterOperator.BeginsWith => 2, FilterOperator.DoesntBeginWith => 3,
                FilterOperator.Contains => 4, FilterOperator.DoesntContain => 5, FilterOperator.IsMissing => 6, FilterOperator.IsNotMissing => 7,
                FilterOperator.HasSynonyms => 8, FilterOperator.NoSynonyms => 9, FilterOperator.EndsWith => 10, FilterOperator.Greater => 11,
                FilterOperator.Less => 12, FilterOperator.Between => 13, FilterOperator.HasXRef => 14, _ => 15,
            };
        return new XElement("cond",
            new XAttribute("id", c.Subject == FilterSubject.Term ? "10" : "0"),
            new XAttribute("opType", picklist ? "2" : "1"),
            new XAttribute("display", picklist ? "1" : "0"),
            new XAttribute("selection", "0"),
            new XAttribute("selOp", selOp.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("val1", c.Value1), new XAttribute("val2", c.Value2),
            new XAttribute("CondPath", $"{language}->{name}"),
            new XAttribute("parent", parent),
            new XAttribute("prevOp", c.And ? "1" : "0"),
            new XAttribute("applyOn", ((int)c.Terms).ToString(CultureInfo.InvariantCulture)));
    }

    // ---- MultiTerm's stylesheet ----

    /// <summary>
    /// The XPath of the values a condition looks at, with the test that makes it true: one or more of them match, none
    /// do (the negative operators, missing, a yes/no field that is not ticked), or more or fewer than two terms.
    /// </summary>
    private static (string Select, string Test) Stylesheet(FilterCondition c, FieldType type, TermbaseDefinition definition)
    {
        var lg = c.Index switch
        {
            FilterCondition.AnyIndex or FilterCondition.EntryLevel or "" => "lG",
            FilterCondition.Source or FilterCondition.Target => $"lG[l/@type='{c.Index}' and l/@lang='{c.Index}']",
            _ when definition.Index(c.Index) is { } ix => $"lG[l/@type={Literal(ix.Name)} and l/@lang={Literal(ix.Locale)}]",
            _ => $"lG[l/@type={Literal(c.Index)}]",
        };
        var under = c.Level switch
        {
            FilterLevel.Entry => "/cG",
            FilterLevel.Language => "/cG/" + lg,
            _ => $"/cG/{lg}/tG[position() = 1]",
        };
        var subject = c.Subject;
        var nodes = subject switch
        {
            FilterSubject.EntryNumber => "/cG/c",
            FilterSubject.Term when c.Terms == FilterTerms.First || c.Path == FilterCondition.FirstTermPath => $"/cG/{lg}/tG[position() = 1]/t",
            FilterSubject.Term => $"/cG/{lg}/tG/t",
            FilterSubject.Field => $"{under}/dG[d/@type={Literal(c.Field!)}]/d",
            _ => $"{under}/{c.Path}",
        };
        const string any = "count($path) > 0", none = "count($path) = 0";
        switch (c.Operator)
        {
            case FilterOperator.HasSynonyms: return (nodes, "count($path) > 1");
            case FilterOperator.NoSynonyms: return (nodes, "count($path) < 2");
            case FilterOperator.IsMissing: return (nodes, none);
            case FilterOperator.IsNotMissing: return (nodes, any);
            case FilterOperator.HasXRef: return (nodes + "[xref]", any);
            case FilterOperator.XRefTo: return (nodes + $"[xref[contains(string(.), {Literal(c.Value1)}) or contains(@Tlink, {Literal(c.Value1)})]]", any);
        }
        var kind = subject switch
        {
            FilterSubject.CreatedOn or FilterSubject.ChangedOn => FieldType.Date,
            FilterSubject.EntryNumber => FieldType.Number,
            FilterSubject.Field => type,
            _ => FieldType.Text,
        };
        if (kind == FieldType.Boolean)
        {
            var ticked = FieldValues.IsTrue(c.Value1) || c.Value1 is "1" or "true";
            if (c.Operator == FilterOperator.NotEqual) ticked = !ticked;
            return (nodes + $"[string(.)='{FieldValues.BooleanTrue}']", ticked ? any : none);
        }
        var negative = c.Operator is FilterOperator.NotEqual or FilterOperator.DoesntBeginWith or FilterOperator.DoesntContain;
        var positive = c.Operator switch
        {
            FilterOperator.NotEqual => FilterOperator.Equals,
            FilterOperator.DoesntBeginWith => FilterOperator.BeginsWith,
            FilterOperator.DoesntContain => FilterOperator.Contains,
            _ => c.Operator,
        };
        var predicate = Predicate(positive, kind, c.Value1, c.Value2);
        return (nodes + "[" + predicate + "]", negative ? none : any);
    }

    private static string Predicate(FilterOperator op, FieldType kind, string v1, string v2)
    {
        if (kind == FieldType.Date)
        {
            const string day = "number(translate(substring(string(.), 1, 10), '-', ''))";
            string D(string v) => DateKey(v)?.Replace("-", "", StringComparison.Ordinal) ?? "0";
            return op switch
            {
                FilterOperator.Greater => $"{day} > {D(v1)}",
                FilterOperator.Less => $"{day} < {D(v1)}",
                FilterOperator.Between => $"{day} >= {D(v1)} and {day} <= {D(v2)}",
                _ => $"{day} = {D(v1)}",
            };
        }
        if (kind == FieldType.Number)
        {
            string N(string v) => ParseNumber(v) is double d ? d.ToString("R", CultureInfo.InvariantCulture) : "0";
            const string n = "number(string(.))";
            return op switch
            {
                FilterOperator.Greater => $"{n} > {N(v1)}",
                FilterOperator.Less => $"{n} < {N(v1)}",
                FilterOperator.Between => $"{n} >= {N(v1)} and {n} <= {N(v2)}",
                _ => $"{n} = {N(v1)}",
            };
        }
        const string s = "string(.)";
        return op switch
        {
            FilterOperator.BeginsWith => $"starts-with({s}, {Literal(v1)})",
            FilterOperator.Contains => $"contains({s}, {Literal(v1)})",
            FilterOperator.EndsWith => $"substring({s}, string-length({s}) - string-length({Literal(v1)}) + 1) = {Literal(v1)}",
            _ => $"{s} = {Literal(v1)}",
        };
    }

    /// <summary>An XPath string literal for any text.</summary>
    private static string Literal(string text)
    {
        if (!text.Contains('\'')) return "'" + text + "'";
        if (!text.Contains('"')) return "\"" + text + "\"";
        var parts = text.Split('\'');
        var sb = new StringBuilder("concat(");
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0) sb.Append(", \"'\", ");
            sb.Append('\'').Append(parts[i]).Append('\'');
        }
        return sb.Append(')').ToString();
    }

    // ---- values ----

    /// <summary>The day of a date value as <c>yyyy-MM-dd</c> (its first ten characters when they are one), or null.</summary>
    public static string? DateKey(string value)
    {
        var v = value.Trim();
        if (v.Length >= 10 && DateTime.TryParseExact(v[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return v[..10];
        return FieldValues.TryParseDate(v, out var d) ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
    }

    /// <summary>A number value, including MultiTerm's padded form (<c>-000000000000000003.75000</c>), or null.</summary>
    public static double? ParseNumber(string value) =>
        double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
}
