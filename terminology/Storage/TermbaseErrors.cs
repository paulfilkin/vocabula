namespace Vocabula.Terminology.Storage;

/// <summary>
/// Why a termbase can't be opened or written.  The interface words each one from its code and values in its own
/// language (TbErr_&lt;code&gt; in the application's resources); the exception's Message is English, for the log.
/// </summary>
public enum TermbaseError
{
    /// <summary>The file isn't there.  {0} the file name.</summary>
    NotFound,
    /// <summary>A new termbase's file already exists.  {0} the file name.</summary>
    AlreadyExists,
    /// <summary>SQLite can't read the file.  {0} the file name, {1} SQLite's own reason.</summary>
    NotATermbase,
    /// <summary>The file lacks tables every termbase has.  {0} the file name, {1} the tables, comma-separated.</summary>
    MissingTables,
    /// <summary>The file has no termbase definition.  {0} the file name.</summary>
    NoDefinition,
    /// <summary>The definition can't be read (not XML, or a value that can't be read).  {0} the file name, {1} the reader's reason.</summary>
    DefinitionUnreadable,
    /// <summary>The definition lacks an element every definition has.  {0} the file name, {1} the element.</summary>
    DefinitionIncomplete,
    /// <summary>Another program has locked the entry.  {0} the entry number.</summary>
    EntryLocked,
    /// <summary>Another program has changed the entry since it was read.  {0} the entry number.</summary>
    EntryChanged,
    /// <summary>Another program has deleted the entry since it was read.  {0} the entry number.</summary>
    EntryDeleted,
    /// <summary>A term's language has no index in the termbase.  {0} the index name, {1} its language code.</summary>
    NoIndex,
    /// <summary>The .sdltb helper isn't installed beside Vocabula.  {0} its file name.</summary>
    JetHelperMissing,
    /// <summary>An .sdltb file can't be read.  {0} the file name, {1} the reason the database engine gives.</summary>
    SdltbUnreadable,
    /// <summary>An .sdltb file can't be written.  {0} the file name, {1} the reason the database engine or Windows gives.</summary>
    SdltbNotWritten,
    /// <summary>A changed definition leaves out a language that has terms.  {0} the language, {1} the number of terms.</summary>
    LanguageInUse,
    /// <summary>A changed definition leaves out a field that entries use.  {0} the field, {1} the number of entries.</summary>
    FieldInUse,
    /// <summary>A changed definition gives a field entries use another type.  {0} the field.</summary>
    FieldTypeInUse,
    /// <summary>A changed definition leaves out a picklist value that entries use.  {0} the field, {1} the value.</summary>
    PicklistValueInUse,
    /// <summary>A changed definition no longer places a field where entries use it.  {0} the field, {1} the number of entries.</summary>
    FieldPlaceInUse,
    /// <summary>A definition that can't be saved as it is (see DefinitionCheck).  {0} the first problem's code.</summary>
    DefinitionInvalid,
    /// <summary>A batch can't be undone: an entry it changed or deleted has changed since (#51).  {0} the entry number.</summary>
    BatchChangedSince,
    /// <summary>A termbase can't be compacted while another program is using it (#52).  {0} the file name.</summary>
    CompactBusy,
    /// <summary>A filter can't be saved under a name another filter has (#53).  {0} the name.</summary>
    FilterNameTaken,
    /// <summary>An input model can't be saved under a name another input model has (#65).  {0} the name.</summary>
    InputModelNameTaken,
    /// <summary>A file to import can't be read as XML (#81).  {0} the file name, {1} the reader's reason.</summary>
    ImportUnreadable,
    /// <summary>A file to import isn't MultiTerm XML: no mtf root or no entries (#81).  {0} the file name.</summary>
    ImportNotMultiTermXml,
    /// <summary>A file to import isn't the format its name says (#17).  {0} the file name, {1} the format (TBX, UTX, TMX).</summary>
    ImportWrongFormat,
    /// <summary>A spreadsheet to convert has no column vocabula recognises as a language's terms (#19).  {0} the file name.</summary>
    ImportNoLanguageColumns,
    /// <summary>A bilingual conversion's language isn't in the file (#19).  {0} the file name, {1} the language as given.</summary>
    ConvertNoLanguage,
    /// <summary>A content filter can't be read (#57).  {0} the place (1 for the first character), {1} the text there.</summary>
    ConvertFilterInvalid,
}

/// <summary>A termbase that can't be opened or written: the reason as a code and the values its message needs.</summary>
public class TermbaseException(TermbaseError error, string[] values, Exception? inner = null)
    : Exception(English(error, values), inner)
{
    public TermbaseError Error { get; } = error;
    public IReadOnlyList<string> Values { get; } = values;

    public TermbaseException(TermbaseError error, params string[] values) : this(error, values, null) { }

    /// <summary>The message in English, for the log only.</summary>
    private static string English(TermbaseError error, string[] v) => error switch
    {
        TermbaseError.NotFound => $"{v[0]} was not found.",
        TermbaseError.AlreadyExists => $"A file called {v[0]} already exists.",
        TermbaseError.NotATermbase => $"{v[0]} is not a termbase Vocabula can open: {v[1]}",
        TermbaseError.MissingTables => $"{v[0]} is not a termbase: it has no {v[1]} table(s).",
        TermbaseError.NoDefinition => $"{v[0]} has no termbase definition.",
        TermbaseError.DefinitionUnreadable => $"{v[0]} has a termbase definition Vocabula can't read: {v[1]}",
        TermbaseError.DefinitionIncomplete => $"{v[0]} has a termbase definition Vocabula can't read: it has no {v[1]} element.",
        TermbaseError.EntryLocked => $"Entry {v[0]} is locked by another program.",
        TermbaseError.EntryChanged => $"Entry {v[0]} has been changed by another program.",
        TermbaseError.EntryDeleted => $"Entry {v[0]} has been deleted by another program.",
        TermbaseError.NoIndex => $"The termbase has no {v[0]} ({v[1]}) index.",
        TermbaseError.JetHelperMissing => $"{v[0]}, which reads and writes .sdltb files, is not installed.",
        TermbaseError.SdltbUnreadable => $"{v[0]} can't be read: {v[1]}",
        TermbaseError.SdltbNotWritten => $"{v[0]} can't be written: {v[1]}",
        TermbaseError.LanguageInUse => $"The language {v[0]} can't be removed: it has {v[1]} terms.",
        TermbaseError.FieldInUse => $"The field {v[0]} can't be removed: {v[1]} entries use it.",
        TermbaseError.FieldTypeInUse => $"The field {v[0]} can't change its type: entries use it.",
        TermbaseError.PicklistValueInUse => $"The value {v[1]} can't be removed from {v[0]}: entries use it.",
        TermbaseError.FieldPlaceInUse => $"The field {v[0]} can't be moved or removed: {v[1]} entries use it where it is.",
        TermbaseError.DefinitionInvalid => $"The termbase definition can't be saved: {v[0]}.",
        TermbaseError.BatchChangedSince => $"The batch change can't be undone: entry {v[0]} has changed since.",
        TermbaseError.CompactBusy => $"{v[0]} can't be compacted while another program is using it.",
        TermbaseError.FilterNameTaken => $"There is already a filter called {v[0]}.",
        TermbaseError.InputModelNameTaken => $"There is already an input model called {v[0]}.",
        TermbaseError.ImportUnreadable => $"{v[0]} can't be read: {v[1]}",
        TermbaseError.ImportNotMultiTermXml => $"{v[0]} is not a MultiTerm XML file.",
        TermbaseError.ImportWrongFormat => $"{v[0]} is not a {v[1]} file.",
        TermbaseError.ImportNoLanguageColumns => $"{v[0]} has no column of terms in a language.",
        TermbaseError.ConvertNoLanguage => $"{v[0]} has no language {v[1]}.",
        TermbaseError.ConvertFilterInvalid => $"The filter can't be read at character {v[0]}: {v[1]}",
        _ => error.ToString(),
    };
}

/// <summary>An entry being saved was changed or deleted by another program since it was read.</summary>
public sealed class EntryChangedException(int id, bool deleted)
    : TermbaseException(deleted ? TermbaseError.EntryDeleted : TermbaseError.EntryChanged, id.ToString(System.Globalization.CultureInfo.InvariantCulture))
{
    public int EntryId { get; } = id;
    public bool Deleted { get; } = deleted;
}

/// <summary>
/// Something wrong with a termbase that doesn't stop it being used.  Worded by the interface (TbWarn_&lt;code&gt;).
/// </summary>
public enum TermbaseWarningKind
{
    /// <summary>The definition has no schema; other programs may not open the termbase.</summary>
    NoSchema,
    /// <summary>A language in the definition has no index.  {0} the language name, {1} its code.</summary>
    LanguageWithoutIndex,
    /// <summary>The termbase has no name; other programs may show it without one.</summary>
    NoName,
}

/// <summary>One warning: its kind and the values its message needs.</summary>
public sealed record TermbaseWarning(TermbaseWarningKind Kind, params string[] Values);
