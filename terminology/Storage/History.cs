using System.Security.Cryptography;
using System.Text;

namespace Vocabula.Terminology.Storage;

/// <summary>What a recorded change did to an entry (#20).</summary>
public enum HistoryKind
{
    Added = 1,
    Changed = 2,
    Deleted = 3,
}

/// <summary>Where a recorded change came from (#20).  Stored as its number, so numbers are never reused.</summary>
public enum ChangeSource
{
    Editing = 1,
    Batch = 2,
    Import = 3,
    Update = 4,
    Undo = 5,
    Restore = 6,
    Definition = 7,
    Assistant = 8,
    Duplicates = 10,
    Extract = 11,
}

/// <summary>How long the change history is kept (#20): everything, a number of days, or a number of changes per entry.</summary>
public enum HistoryKeepKind
{
    All,
    Days,
    Versions,
}

/// <summary>How the History window groups changes by date (#20).</summary>
public enum HistoryGrouping
{
    None,
    Day,
    Week,
    Month,
    Year,
}

/// <summary>The start of the day, week, month or year a time falls in, for grouping changes (#20).  No interface text.</summary>
public static class HistoryGroups
{
    /// <param name="firstDay">The first day of the week, from the person's region.</param>
    public static DateTime Start(DateTime time, HistoryGrouping grouping, DayOfWeek firstDay) => grouping switch
    {
        HistoryGrouping.Day => time.Date,
        HistoryGrouping.Week => time.Date.AddDays(-(((int)time.DayOfWeek - (int)firstDay + 7) % 7)),
        HistoryGrouping.Month => new DateTime(time.Year, time.Month, 1),
        HistoryGrouping.Year => new DateTime(time.Year, 1, 1),
        _ => DateTime.MinValue,
    };
}

/// <summary>How long a termbase keeps its change history (#20).</summary>
public sealed record HistoryKeeping(HistoryKeepKind Kind, int Count)
{
    public static readonly HistoryKeeping All = new(HistoryKeepKind.All, 0);
}

/// <summary>
/// One recorded change (#20): the entry, what was done, where it came from, by whom and when, the entry's first term
/// (after the change, or before it for a delete), and the languages and fields the change touched.
/// </summary>
public sealed record HistoryRecord(long Id, int EntryId, HistoryKind Kind, ChangeSource Source, string User, DateTime Time,
    string Term, IReadOnlyList<string> Languages, IReadOnlyList<string> Fields)
{
    /// <summary>Another program changed the entry after this change, before Vocabula changed it again; null when none did.</summary>
    public HistoryOutside? Outside { get; init; }
}

/// <summary>
/// Another program's change after a recorded one (#20): who and when, as that program wrote them into the entry (empty
/// and null when it wrote none), and whether it deleted the entry.
/// </summary>
public sealed record HistoryOutside(string User, DateTime? Time, bool Deleted);

/// <summary>
/// Which changes to list (#20): one entry's, or the termbase's between two days (inclusive), by one person, touching a
/// language or a field (by name).  Newest first, at most <see cref="Limit"/>.
/// </summary>
public sealed record HistoryQuery
{
    public int? EntryId { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    public string? User { get; init; }
    public string? Language { get; init; }
    public string? Field { get; init; }

    /// <summary>Only changes another program's change followed.</summary>
    public bool OutsideOnly { get; init; }

    public int Limit { get; init; } = 10000;
}

/// <summary>
/// A recorded change's two versions of the entry as stored (#20): before it (null for an add) and after it (null for a
/// delete).  <see cref="ChangedOutside"/> is true when another program changed the entry after this change and before
/// the next one Vocabula recorded, so the version after it shown is the later one.
/// </summary>
public sealed record HistoryVersions(HistoryRecord Record, string? Before, string? After, bool ChangedOutside);

/// <summary>
/// Where changes come from when the code making them knows better than the method it calls (#20): the Assistant,
/// Extract, Duplicates.  <c>using var _ = TermbaseHistory.From(ChangeSource.Assistant);</c> around the calls, on the same
/// asynchronous flow.
/// </summary>
public static class TermbaseHistory
{
    private static readonly AsyncLocal<ChangeSource?> Current = new();

    internal static ChangeSource? Source => Current.Value;

    public static IDisposable From(ChangeSource source)
    {
        var was = Current.Value;
        Current.Value = source;
        return new Restore(() => Current.Value = was);
    }

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    /// <summary>A short fingerprint of an entry's stored text, to tell whether it changed between two recorded changes.</summary>
    internal static long Fingerprint(string text) => BitConverter.ToInt64(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0);
}
