using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Languages;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search;

namespace Vocabula.Terminology.Storage;

/// <summary>What a batch change does (#51).</summary>
public enum BatchVerb
{
    /// <summary>Change matching values (of a field, or terms) to a new value or by replacing what matched.</summary>
    Change,
    /// <summary>Give a field this value, adding it where it is missing.</summary>
    Set,
    /// <summary>Add a field with this value, except where it can't repeat and is already there.</summary>
    Add,
    /// <summary>Remove matching values (of a field, or terms).</summary>
    Remove,
    /// <summary>Delete the entries in which a value matches, or all of them.</summary>
    Delete,
}

/// <summary>How a value is matched.</summary>
public enum MatchMode
{
    /// <summary>Whatever the value is.</summary>
    Any,
    Contains,
    Exactly,
    StartsWith,
    /// <summary>The whole value against a wildcard: <c>*</c> any text, <c>?</c> one character.</summary>
    Wildcard,
    /// <summary>A .NET regular expression, anywhere in the value; a replacement may use <c>$1</c> and <c>${name}</c>.</summary>
    Pattern,
}

/// <summary>A match: the mode, the text or pattern, and whether case counts.  Without case, by the language's rules.</summary>
public sealed record BatchMatch(MatchMode Mode, string Text = "", bool MatchCase = false)
{
    /// <summary>Whatever the value is.</summary>
    public static BatchMatch Any { get; } = new(MatchMode.Any);

    /// <summary>How long a pattern may run on one value before the value counts as not matched (and is reported).</summary>
    public static readonly TimeSpan PatternTimeout = TimeSpan.FromMilliseconds(500);

    /// <summary>For a pattern that isn't a valid regular expression, the position (from 1) where it goes wrong; otherwise null.</summary>
    public int? PatternError()
    {
        if (Mode != MatchMode.Pattern) return null;
        try
        {
            _ = new Regex(Text, RegexOptions.None, PatternTimeout);
            return null;
        }
        catch (RegexParseException e)
        {
            return Math.Max(1, e.Offset);
        }
    }

    /// <summary>Whether the match has what it needs: text for every mode but Any, and a valid pattern.</summary>
    public bool IsComplete => Mode == MatchMode.Any || (Text.Length > 0 && PatternError() is null);
}

/// <summary>
/// One batch change: the verb; what it works on, a field (by name) or the terms (<see cref="Field"/> null); in which
/// language (null any; ignored for fields on the entry); at which place for a field placed at more than one (null all);
/// which values (<see cref="Match"/>); and the new value or the replacement.
/// </summary>
public sealed record BatchChange(BatchVerb Verb, string? Field, BatchMatch Match, string Value = "")
{
    public string? Language { get; init; }
    public DefinitionUsage.Place? Place { get; init; }

    public bool OnTerms => Field is null;
}

/// <summary>One value changed in one entry: where, and before and after (null before: added; null after: removed).</summary>
public sealed record BatchEdit(DefinitionUsage.Place Place, string? Language, string? Term, string? Field, string? Before, string? After);

/// <summary>What a batch change does to one entry.</summary>
public sealed class BatchEntryResult
{
    public bool Delete { get; init; }
    public List<BatchEdit> Edits { get; } = [];
    /// <summary>Errors the change would bring into the entry; the entry is then left as it is.</summary>
    public List<EntryProblem> Problems { get; } = [];
    /// <summary>A pattern ran too long on one of the entry's values; the entry is then left as it is.</summary>
    public bool TimedOut { get; set; }

    public bool Changes => (Delete || Edits.Count > 0) && Problems.Count == 0 && !TimedOut;
}

/// <summary>Tests and replaces values for a <see cref="BatchMatch"/>.</summary>
public sealed class BatchMatcher
{
    private readonly BatchMatch _match;
    private readonly Regex? _regex;

    public BatchMatcher(BatchMatch match)
    {
        _match = match;
        var options = match.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase;
        if (match.Mode == MatchMode.Pattern) _regex = new Regex(match.Text, options, BatchMatch.PatternTimeout);
        else if (match.Mode == MatchMode.Wildcard) _regex = new Regex("^" + WildcardToRegex(match.Text) + "$", options | RegexOptions.Singleline, BatchMatch.PatternTimeout);
    }

    private static string WildcardToRegex(string wildcard)
    {
        var sb = new StringBuilder();
        foreach (var c in wildcard)
            sb.Append(c switch { '*' => ".*", '?' => ".", _ => Regex.Escape(c.ToString()) });
        return sb.ToString();
    }

    private CompareOptions Options => _match.MatchCase ? CompareOptions.None : CompareOptions.IgnoreCase;

    /// <summary>Where a pattern first matches in the value, or null (Pattern only; a search's highlight, #64).  May
    /// throw <see cref="RegexMatchTimeoutException"/>.</summary>
    public TextSpan? Find(string value)
    {
        if (_regex is null) throw new InvalidOperationException("Find is for patterns.");
        var m = _regex.Match(value);
        return m.Success ? new TextSpan(m.Index, m.Length) : null;
    }

    /// <summary>Whether the value matches, comparing by the culture's rules.  May throw <see cref="RegexMatchTimeoutException"/>.</summary>
    public bool IsMatch(string value, CultureInfo culture)
    {
        var compare = culture.CompareInfo;
        return _match.Mode switch
        {
            MatchMode.Any => true,
            MatchMode.Contains => compare.IndexOf(value, _match.Text, Options) >= 0,
            MatchMode.Exactly => compare.Compare(value, _match.Text, Options) == 0,
            MatchMode.StartsWith => compare.IsPrefix(value, _match.Text, Options),
            _ => _regex!.IsMatch(value),
        };
    }

    /// <summary>
    /// The value changed: what matched replaced by <paramref name="replacement"/> (every occurrence for Contains, the
    /// start for StartsWith, through the regular expression for Pattern, with its groups), or the whole value for the
    /// other modes.
    /// </summary>
    public string Replace(string value, string replacement, CultureInfo culture)
    {
        switch (_match.Mode)
        {
            case MatchMode.Contains:
            {
                var compare = culture.CompareInfo;
                var sb = new StringBuilder();
                var at = 0;
                while (at <= value.Length)
                {
                    var i = compare.IndexOf(value.AsSpan(at), _match.Text.AsSpan(), Options, out var length);
                    if (i < 0 || length == 0) break;
                    sb.Append(value, at, i).Append(replacement);
                    at += i + length;
                }
                return sb.Append(value, at, value.Length - at).ToString();
            }
            case MatchMode.StartsWith:
            {
                var compare = culture.CompareInfo;
                return compare.IsPrefix(value.AsSpan(), _match.Text.AsSpan(), Options, out var length) ? replacement + value[length..] : value;
            }
            case MatchMode.Pattern:
                return _regex!.Replace(value, replacement);
            default:
                return replacement;
        }
    }
}

/// <summary>
/// Applies a <see cref="BatchChange"/> to one entry (#51): the values it touches, in the entry's XML, with the edits
/// made and any errors the change would bring in (checked with <see cref="EntryValidator"/>; errors the entry had
/// already don't count).  The caller saves the entry or not.
/// </summary>
public static class BatchRewrite
{
    public static BatchEntryResult Apply(Entry entry, BatchChange change, TermbaseDefinition definition)
    {
        var before = Errors(entry, definition);
        BatchEntryResult result;
        try
        {
            result = change.Verb switch
            {
                BatchVerb.Delete => new BatchEntryResult { Delete = change.Match.Mode == MatchMode.Any || Values(entry, change).Any(v => Matches(v, change)) },
                BatchVerb.Set or BatchVerb.Add => SetOrAdd(entry, change, definition),
                _ => ChangeOrRemove(entry, change),
            };
        }
        catch (RegexMatchTimeoutException)
        {
            return new BatchEntryResult { TimedOut = true };
        }
        if (result.Delete || result.Edits.Count == 0) return result;
        foreach (var p in EntryValidator.Check(entry, definition).Where(p => p.IsError && !before.Contains(Key(p))))
            result.Problems.Add(p);
        return result;
    }

    private static HashSet<string> Errors(Entry entry, TermbaseDefinition def) =>
        EntryValidator.Check(entry, def).Where(p => p.IsError).Select(Key).ToHashSet(StringComparer.Ordinal);

    private static string Key(EntryProblem p) => p.Kind + "|" + string.Join("|", p.Values);

    /// <summary>A value the change may touch: a term or a field's value, where it is, and its language's culture.</summary>
    private sealed record Value(XElement Element, DefinitionUsage.Place Place, string? Language, string? Term, string Text, CultureInfo Culture);

    private static CultureInfo CultureOf(string? locale) =>
        locale is null ? CultureInfo.InvariantCulture : MultiTermLocales.ToCulture(locale) ?? CultureInfo.InvariantCulture;

    private static bool InLanguage(BatchChange change, string indexName) =>
        change.Language is null || string.Equals(change.Language, indexName, StringComparison.OrdinalIgnoreCase);

    /// <summary>The terms, or the values of the field, the change looks at: in its language and at its place.</summary>
    private static IEnumerable<Value> Values(Entry entry, BatchChange change)
    {
        if (change.OnTerms)
        {
            foreach (var lg in entry.Languages.Where(l => InLanguage(change, l.IndexName)))
                foreach (var tg in lg.Terms)
                    yield return new Value(tg.Xml, DefinitionUsage.Place.Term, lg.IndexName, tg.Text, tg.Text, CultureOf(lg.Locale));
            yield break;
        }
        foreach (var group in entry.Xml.Descendants("descripGrp").ToList())
        {
            if ((string?)group.Element("descrip")?.Attribute("type") != change.Field) continue;
            var place = PlaceOf(group);
            if (change.Place is { } wanted && wanted != place) continue;
            var lg = group.Ancestors("languageGrp").FirstOrDefault() is { } l ? new LanguageGroup(l) : null;
            if (lg is not null && !InLanguage(change, lg.IndexName)) continue;
            var term = group.Ancestors("termGrp").FirstOrDefault() is { } t ? new TermGroup(t).Text : null;
            yield return new Value(group, place, lg?.IndexName, term, new Field(group).Value, CultureOf(lg?.Locale));
        }
    }

    private static DefinitionUsage.Place PlaceOf(XElement group) => group.Parent?.Name.LocalName switch
    {
        "conceptGrp" => DefinitionUsage.Place.Entry,
        "languageGrp" => DefinitionUsage.Place.Language,
        "termGrp" => DefinitionUsage.Place.Term,
        _ => DefinitionUsage.Place.SubField,
    };

    [ThreadStatic] private static Dictionary<BatchMatch, BatchMatcher>? _matchers;

    private static BatchMatcher MatcherFor(BatchMatch match)
    {
        _matchers ??= [];
        if (!_matchers.TryGetValue(match, out var m))
        {
            if (_matchers.Count > 32) _matchers.Clear();
            _matchers[match] = m = new BatchMatcher(match);
        }
        return m;
    }

    private static bool Matches(Value v, BatchChange change) => MatcherFor(change.Match).IsMatch(v.Text, v.Culture);

    private static BatchEntryResult ChangeOrRemove(Entry entry, BatchChange change)
    {
        var result = new BatchEntryResult();
        var matcher = MatcherFor(change.Match);
        foreach (var v in Values(entry, change).ToList())
        {
            if (!matcher.IsMatch(v.Text, v.Culture)) continue;
            var after = change.Verb == BatchVerb.Remove ? "" : matcher.Replace(v.Text, change.Value, v.Culture);
            if (after == v.Text) continue;
            var name = change.OnTerms ? null : change.Field;
            // An empty result takes the term or field out, rather than leaving it empty.
            if (after.Length == 0)
            {
                v.Element.Remove();
                result.Edits.Add(new BatchEdit(v.Place, v.Language, v.Term, name, v.Text, null));
                continue;
            }
            if (change.OnTerms) new TermGroup(v.Element).Text = after;
            else
            {
                var field = new Field(v.Element);
                if (field.HasXrefs) field.SetValue(after, field.Links);
                else field.Value = after;
            }
            result.Edits.Add(new BatchEdit(v.Place, v.Language, change.OnTerms ? after : v.Term, name, v.Text, after));
        }
        return result;
    }

    /// <summary>Set or Add a field at each place the definition puts it (or the place chosen), in the chosen language.</summary>
    private static BatchEntryResult SetOrAdd(Entry entry, BatchChange change, TermbaseDefinition def)
    {
        var result = new BatchEntryResult();
        if (change.Field is not { } name) return result;
        var places = new List<(DefinitionUsage.Place Place, StructureNode Node)>();
        void From(StructureNode? level, DefinitionUsage.Place place)
        {
            if (level?.Children.FirstOrDefault(c => c.Level == StructureLevel.Field && c.Name == name) is { } node
                && (change.Place is null || change.Place == place))
                places.Add((place, node));
        }
        From(def.Structure, DefinitionUsage.Place.Entry);
        From(def.IndexLevel, DefinitionUsage.Place.Language);
        From(def.TermLevel, DefinitionUsage.Place.Term);

        foreach (var (place, node) in places)
        {
            var containers = place switch
            {
                DefinitionUsage.Place.Entry => [(entry.Xml, (string?)null, (string?)null, (Func<Field>)(() => entry.AddField(name, change.Value)))],
                DefinitionUsage.Place.Language => entry.Languages.Where(l => InLanguage(change, l.IndexName))
                    .Select(l => (l.Xml, (string?)l.IndexName, (string?)null, (Func<Field>)(() => l.AddField(name, change.Value)))).ToList(),
                _ => entry.Languages.Where(l => InLanguage(change, l.IndexName))
                    .SelectMany(l => l.Terms.Select(t => (t.Xml, (string?)l.IndexName, (string?)t.Text, (Func<Field>)(() => t.AddField(name, change.Value))))).ToList(),
            };
            foreach (var (xml, language, term, add) in containers)
            {
                var existing = Field.In(xml).Where(f => f.Type == name).ToList();
                if (change.Verb == BatchVerb.Set && existing.Count > 0)
                {
                    foreach (var f in existing.Where(f => f.Value != change.Value))
                    {
                        var was = f.Value;
                        f.Value = change.Value;
                        result.Edits.Add(new BatchEdit(place, language, term, name, was, change.Value));
                    }
                    continue;
                }
                if (change.Verb == BatchVerb.Add && existing.Count > 0 && !node.Multiple) continue;
                add();
                result.Edits.Add(new BatchEdit(place, language, term, name, null, change.Value));
            }
        }
        return result;
    }
}

/// <summary>Which entries a batch change covers: the hits of a search (all of them), these entries, or every entry.</summary>
public sealed record BatchScope
{
    public SearchQuery? Query { get; private init; }
    public IReadOnlyList<int>? Entries { get; private init; }

    public static BatchScope Hits(SearchQuery query) => new() { Query = query with { MaxHits = int.MaxValue } };
    public static BatchScope Of(IEnumerable<int> entries) => new() { Entries = entries.Distinct().ToList() };
    public static BatchScope All { get; } = new();
}
