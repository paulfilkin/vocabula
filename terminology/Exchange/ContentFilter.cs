using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Vocabula.Terminology.Languages;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Terminology.Exchange;

/// <summary>
/// The Convert workspace's content filter (#57, TDD 9.19), in Glossary Converter's syntax: conditions
/// <c>path op value</c> joined by <c>NOT</c>, <c>AND</c> and <c>OR</c> (in that order of binding, left to right; brackets
/// too).  Paths: <c>Field</c> (an entry field), <c>Lang.Field</c> (a language field), <c>Lang.Term</c> (the terms),
/// <c>Lang.Term.Field</c> (a term field), <c>CreationDate</c>, <c>ModificationDate</c>, <c>CreatedBy</c>,
/// <c>ChangedBy</c>; a language by name or code; a name with spaces in quotes.  Operators: <c>=</c> a value matches
/// (ignoring case), <c>==</c> matches (case counts), <c>!=</c> and <c>!==</c> none matches, <c>&lt;</c> and <c>&gt;</c>
/// a value is less or more (as numbers, dates, or text).  A value is a regular expression for the whole value, in
/// quotes when it holds spaces; <c>*any*</c> is any value at all and <c>*none*</c> none.
/// </summary>
public sealed class ContentFilter
{
    private abstract record Node;
    private sealed record And(Node Left, Node Right) : Node;
    private sealed record Or(Node Left, Node Right) : Node;
    private sealed record Not(Node Inner) : Node;
    private sealed record Condition(string[] Path, string Op, string Value, Regex? Pattern) : Node;

    private readonly Node _root;

    private ContentFilter(Node root) => _root = root;

    /// <summary>
    /// Reads a filter.  A mistake is <see cref="TermbaseError.ConvertFilterInvalid"/> with the place (1 for the first
    /// character) and the text there.
    /// </summary>
    public static ContentFilter Parse(string text) => new(new Parser(text).Read());

    /// <summary>Whether a filter reads, without throwing; the error when it doesn't.</summary>
    public static TermbaseException? Check(string text)
    {
        try
        {
            Parse(text);
            return null;
        }
        catch (TermbaseException ex)
        {
            return ex;
        }
    }

    /// <summary>Whether an entry passes the filter.</summary>
    public bool Matches(Entry entry) => Eval(_root, entry);

    private static bool Eval(Node node, Entry entry) => node switch
    {
        And a => Eval(a.Left, entry) && Eval(a.Right, entry),
        Or o => Eval(o.Left, entry) || Eval(o.Right, entry),
        Not n => !Eval(n.Inner, entry),
        Condition c => Test(c, entry),
        _ => false,
    };

    private static bool Test(Condition c, Entry entry)
    {
        var values = Values(c.Path, entry).Select(v => v.Trim()).Where(v => v.Length > 0).ToList();
        var any = c.Value.Equals("*any*", StringComparison.OrdinalIgnoreCase);
        var none = c.Value.Equals("*none*", StringComparison.OrdinalIgnoreCase);
        switch (c.Op)
        {
            case "=" or "==":
                if (any) return values.Count > 0;
                if (none) return values.Count == 0;
                return values.Any(c.Pattern!.IsMatch);
            case "!=" or "!==":
                if (any) return values.Count == 0;
                if (none) return values.Count > 0;
                return !values.Any(c.Pattern!.IsMatch);
            default:
                return values.Any(v => Compare(v, c.Value) is { } order && (c.Op == "<" ? order < 0 : order > 0));
        }
    }

    /// <summary>Two values in order: as numbers when both are, as dates when both are, otherwise as text.</summary>
    private static int? Compare(string a, string b)
    {
        if (double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
            return x.CompareTo(y);
        if (DateTime.TryParse(a, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && DateTime.TryParse(b, CultureInfo.InvariantCulture, DateTimeStyles.None, out var e))
            return d.CompareTo(e);
        return string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase);
    }

    /// <summary>The values a path names in an entry.</summary>
    private static IEnumerable<string> Values(string[] path, Entry entry)
    {
        if (path.Length == 1)
        {
            return path[0].ToLowerInvariant() switch
            {
                "creationdate" => entry.Transactions.Where(t => t.Type == "origination").Select(t => Date(t)),
                "modificationdate" => entry.Transactions.Where(t => t.Type == "modification").Select(t => Date(t)),
                "createdby" => entry.Transactions.Where(t => t.Type == "origination").Select(t => t.User),
                "changedby" => entry.Transactions.Where(t => t.Type == "modification").Select(t => t.User),
                _ => FieldValues(entry.Fields, path[0]),
            };
        }
        var languages = entry.Languages.Where(l => IsLanguage(l, path[0])).ToList();
        if (path.Length == 2)
            return path[1].Equals("Term", StringComparison.OrdinalIgnoreCase)
                ? languages.SelectMany(l => l.Terms.Select(t => t.Text))
                : languages.SelectMany(l => FieldValues(l.Fields, path[1]));
        return languages.SelectMany(l => l.Terms).SelectMany(t => FieldValues(t.Fields, path[2]));
    }

    private static string Date(Transaction t) => t.Date?.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) ?? t.DateText;

    private static IEnumerable<string> FieldValues(IEnumerable<Field> fields, string name) =>
        fields.SelectMany(f => f.SubFields.Prepend(f)).Where(f => string.Equals(f.Type, name, StringComparison.OrdinalIgnoreCase)).Select(f => f.Value);

    /// <summary>Whether a language group is the language named: its name, its code (en-GB, EN-GB), or its language (en, English).</summary>
    public static bool IsLanguage(LanguageGroup language, string named)
    {
        if (string.Equals(language.IndexName, named, StringComparison.OrdinalIgnoreCase) || string.Equals(language.Locale, named, StringComparison.OrdinalIgnoreCase))
            return true;
        if (MultiTermLocales.ToCulture(language.Locale) is not { } culture) return false;
        if (string.Equals(culture.Name, named, StringComparison.OrdinalIgnoreCase)) return true;
        var neutral = culture.IsNeutralCulture ? culture : culture.Parent;
        return string.Equals(neutral.TwoLetterISOLanguageName, named, StringComparison.OrdinalIgnoreCase)
            || string.Equals(neutral.EnglishName, named, StringComparison.OrdinalIgnoreCase)
            || string.Equals(neutral.NativeName, named, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Reads the syntax by recursive descent: OR of ANDs of NOTs of conditions or bracketed filters.</summary>
    private sealed class Parser(string text)
    {
        private int _at;

        public Node Read()
        {
            Skip();
            if (_at >= text.Length) throw Error();
            var node = OrExpr();
            Skip();
            if (_at < text.Length) throw Error();
            return node;
        }

        private TermbaseException Error() =>
            new(TermbaseError.ConvertFilterInvalid, [(_at + 1).ToString(CultureInfo.InvariantCulture), _at < text.Length ? text[_at..Math.Min(text.Length, _at + 20)] : ""]);

        private void Skip()
        {
            while (_at < text.Length && char.IsWhiteSpace(text[_at])) _at++;
        }

        private bool Keyword(string word)
        {
            Skip();
            if (_at + word.Length > text.Length || string.Compare(text, _at, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) != 0) return false;
            var end = _at + word.Length;
            if (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] != '(') return false;
            _at = end;
            return true;
        }

        private Node OrExpr()
        {
            var node = AndExpr();
            while (Keyword("OR")) node = new Or(node, AndExpr());
            return node;
        }

        private Node AndExpr()
        {
            var node = NotExpr();
            while (Keyword("AND")) node = new And(node, NotExpr());
            return node;
        }

        private Node NotExpr() => Keyword("NOT") ? new Not(NotExpr()) : Primary();

        private Node Primary()
        {
            Skip();
            if (_at < text.Length && text[_at] == '(')
            {
                _at++;
                var inner = OrExpr();
                Skip();
                if (_at >= text.Length || text[_at] != ')') throw Error();
                _at++;
                return inner;
            }
            var path = Path();
            Skip();
            var op = Op();
            Skip();
            var valueStart = _at;
            var value = Value();
            Regex? pattern = null;
            if (op is "=" or "==" or "!=" or "!==" && !value.Equals("*any*", StringComparison.OrdinalIgnoreCase) && !value.Equals("*none*", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var options = RegexOptions.CultureInvariant | (op is "=" or "!=" ? RegexOptions.IgnoreCase : RegexOptions.None);
                    pattern = new Regex("^(?:" + value + ")$", options, TimeSpan.FromSeconds(1));
                }
                catch (ArgumentException)
                {
                    // Said where the value starts.
                    _at = valueStart;
                    throw Error();
                }
            }
            return new Condition(path, op, value, pattern);
        }

        /// <summary>A path: names (quoted, or up to a dot, a space or an operator) joined by dots.</summary>
        private string[] Path()
        {
            var parts = new List<string>();
            while (true)
            {
                Skip();
                var part = Quoted() ?? Word(c => c is '.' or '=' or '!' or '<' or '>' or '(' or ')' || char.IsWhiteSpace(c));
                if (part.Length == 0) throw Error();
                parts.Add(part);
                if (_at < text.Length && text[_at] == '.') { _at++; continue; }
                break;
            }
            if (parts.Count > 3) throw Error();
            return [.. parts];
        }

        private string Op()
        {
            foreach (var op in new[] { "!==", "==", "!=", "=", "<", ">" })
                if (string.CompareOrdinal(text, _at, op, 0, op.Length) == 0) { _at += op.Length; return op; }
            throw Error();
        }

        private string Value()
        {
            var value = Quoted() ?? Word(c => c is '(' or ')' || char.IsWhiteSpace(c));
            if (value.Length == 0) throw Error();
            return value;
        }

        /// <summary>A quoted text, a doubled quote standing for one; null when none starts here.</summary>
        private string? Quoted()
        {
            if (_at >= text.Length || text[_at] != '"') return null;
            var sb = new StringBuilder();
            _at++;
            while (_at < text.Length)
            {
                if (text[_at] == '"')
                {
                    if (_at + 1 < text.Length && text[_at + 1] == '"') { sb.Append('"'); _at += 2; continue; }
                    _at++;
                    return sb.ToString();
                }
                sb.Append(text[_at++]);
            }
            throw Error();
        }

        private string Word(Func<char, bool> stop)
        {
            var start = _at;
            while (_at < text.Length && !stop(text[_at])) _at++;
            return text[start.._at];
        }
    }
}
