using System.Globalization;
using System.Xml.Linq;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Terminology.Exchange;

/// <summary>
/// The files of picture (multimedia) fields when converting (#81, TDD 9.19): in a termbase they are stored with the
/// entry; in a glossary file the field holds the file's name and the file is in a folder beside it,
/// <c>media_&lt;file name&gt;</c>, as MultiTerm XML has it.  Names are made safe and unique before writing, so the name in
/// a cell or a TBX note is the file in the folder.
/// </summary>
public static class Pictures
{
    /// <summary>The folder beside a file that holds its pictures.</summary>
    public static string Folder(string path) => MultiTermXml.MediaFolder(path);

    /// <summary>A picture field's value as a file name: no folders or characters Windows refuses, the extension added when missing.</summary>
    internal static string SafeFileName(string value, string extension)
    {
        var name = string.Concat(Path.GetFileName(value.Trim()).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        if (name.Length == 0) name = "file";
        if (Path.GetExtension(name).Length == 0 && extension.Length > 0) name += "." + extension.TrimStart('.');
        return name;
    }

    /// <summary>A name not yet used for different content: <c>photo.png</c>, then <c>photo (2).png</c>…</summary>
    private static string Unique(string name, Func<string, bool> taken)
    {
        if (!taken(name)) return name;
        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        for (var n = 2; ; n++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"{stem} ({n}){extension}");
            if (!taken(candidate)) return candidate;
        }
    }

    /// <summary>The picture fields of an entry that have a stored file: each field's group and the file's id.</summary>
    private static IEnumerable<(XElement Group, int Id)> Stored(Entry entry) =>
        entry.Xml.Descendants("descripGrp")
            .Select(g => (Group: g, Id: new Field(g).MultimediaId))
            .Where(x => x.Id is > 0 && x.Group.Element("descrip") is not null)
            .Select(x => (x.Group, x.Id!.Value))
            .ToList();

    /// <summary>
    /// Gives every stored picture of a working copy a safe, unique file name as its field's value, rewriting the entries
    /// as they are (no history).  Returns how many pictures it has.
    /// </summary>
    public static int Name(TtbTermbase termbase, CancellationToken cancel = default)
    {
        var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var count = 0;
        var changed = new List<Entry>();
        foreach (var id in termbase.EntryIds())
        {
            cancel.ThrowIfCancellationRequested();
            if (termbase.GetEntry(id) is not { } entry) continue;
            var dirty = false;
            foreach (var (group, fileId) in Stored(entry))
            {
                if (termbase.GetFile(fileId) is not { } file) continue;
                var descrip = group.Element("descrip")!;
                var name = Unique(SafeFileName(descrip.Value, file.Extension), n => used.TryGetValue(n, out var other) && other != fileId);
                used[name] = fileId;
                count++;
                if (name == descrip.Value) continue;
                descrip.Value = name;
                dirty = true;
            }
            if (!dirty) continue;
            entry.Id = id;
            changed.Add(entry);
            if (changed.Count == 500) { termbase.RewriteAsIs(changed); changed.Clear(); }
        }
        if (changed.Count > 0) termbase.RewriteAsIs(changed);
        return count;
    }

    /// <summary>Writes a termbase's stored pictures into a folder, each under its field's value (see <see cref="Name"/>).  Returns how many.</summary>
    public static int Write(TtbTermbase termbase, string folder, CancellationToken cancel = default)
    {
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in termbase.EntryIds())
        {
            cancel.ThrowIfCancellationRequested();
            if (termbase.GetEntry(id) is not { } entry) continue;
            foreach (var (group, fileId) in Stored(entry))
            {
                var name = group.Element("descrip")!.Value;
                if (written.Contains(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
                if (termbase.GetFile(fileId) is not { } file) continue;
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, name), file.Data);
                written.Add(name);
            }
        }
        return written.Count;
    }

    /// <summary>An entry from one termbase made ready for another: its stored pictures attached, so the other stores them.</summary>
    public static Entry Carry(TtbTermbase from, Entry entry)
    {
        foreach (var (group, fileId) in Stored(entry))
            if (from.GetFile(fileId) is { } file) new Field(group).AttachFile(file, group.Element("descrip")!.Value);
        return entry;
    }

    /// <summary>
    /// The fields whose every value names a file in the folder (at any level, sub-fields too): a glossary file's picture
    /// fields.  None when the folder isn't there.
    /// </summary>
    public static IReadOnlySet<string> FieldsWithFiles(IEnumerable<Entry> entries, string folder)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        if (!Directory.Exists(folder)) return found;
        var not = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in entries.SelectMany(e => e.Xml.Descendants("descripGrp")))
        {
            var field = new Field(group);
            if (field.Type.Length == 0 || field.Value.Trim().Length == 0) continue;
            if (TermbaseImport.MediaFile(folder, group) is null) not.Add(field.Type);
            else found.Add(field.Type);
        }
        found.ExceptWith(not);
        return found;
    }

    /// <summary>Attaches the folder's files to the entries' fields of these names that name one.  Returns how many.</summary>
    public static int Attach(IEnumerable<Entry> entries, string folder, IReadOnlySet<string> fields)
    {
        var count = 0;
        if (fields.Count == 0) return 0;
        foreach (var group in entries.SelectMany(e => e.Xml.Descendants("descripGrp")).ToList())
        {
            var field = new Field(group);
            if (!fields.Contains(field.Type) || field.PendingFile is not null) continue;
            if (TermbaseImport.MediaFile(folder, group) is not { } path) continue;
            field.AttachFile(new StoredFile(Path.GetExtension(path).TrimStart('.'), File.ReadAllBytes(path)), field.Value.Trim());
            count++;
        }
        return count;
    }

    /// <summary>The fields of entries that have a picture attached and not yet stored: after a mapping, the picture fields by their new names (#83).</summary>
    public static IReadOnlySet<string> FieldsAttached(IEnumerable<Entry> entries) =>
        entries.SelectMany(e => e.Xml.Descendants("descripGrp"))
            .Where(g => g.Annotation<StoredFile>() is not null)
            .Select(g => new Field(g).Type)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Pictures gathered from several inputs for a merge (#81): each under a name unique among them, so entries combined
    /// from different files still find their own.
    /// </summary>
    public sealed class Store
    {
        private readonly Dictionary<string, StoredFile> _files = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The fields that hold pictures in any input.</summary>
        public HashSet<string> Fields { get; } = new(StringComparer.Ordinal);

        public int Count => _files.Count;

        /// <summary>Keeps a field's file under its value, renamed when that name holds a different file; the field takes the name.</summary>
        public void Keep(XElement group, StoredFile file)
        {
            var descrip = group.Element("descrip");
            if (descrip is null) return;
            var name = Unique(SafeFileName(descrip.Value, file.Extension),
                n => _files.TryGetValue(n, out var other) && !other.Data.AsSpan().SequenceEqual(file.Data));
            _files[name] = file;
            descrip.Value = name;
            group.Attribute("multimedia")?.Remove();
            group.RemoveAnnotations<StoredFile>();
            Fields.Add(new Field(group).Type);
        }

        /// <summary>Keeps the pictures of entries read from a termbase.</summary>
        public void KeepFrom(TtbTermbase termbase, IEnumerable<Entry> entries)
        {
            foreach (var entry in entries)
                foreach (var (group, fileId) in Stored(entry))
                    if (termbase.GetFile(fileId) is { } file) Keep(group, file);
        }

        /// <summary>Keeps the pictures in the folder beside a file, for the fields that name them.</summary>
        public void KeepFrom(string folder, IEnumerable<Entry> entries)
        {
            var list = entries.ToList();
            var fields = FieldsWithFiles(list, folder);
            if (fields.Count == 0) return;
            foreach (var group in list.SelectMany(e => e.Xml.Descendants("descripGrp")).ToList())
            {
                if (!fields.Contains(new Field(group).Type)) continue;
                if (TermbaseImport.MediaFile(folder, group) is not { } path) continue;
                Keep(group, new StoredFile(Path.GetExtension(path).TrimStart('.'), File.ReadAllBytes(path)));
            }
        }

        /// <summary>Attaches the kept files to entries' picture fields, just before they are added to a termbase.</summary>
        public void Attach(IEnumerable<Entry> entries)
        {
            foreach (var group in entries.SelectMany(e => e.Xml.Descendants("descripGrp")).ToList())
            {
                var field = new Field(group);
                if (!Fields.Contains(field.Type) || field.PendingFile is not null) continue;
                if (_files.TryGetValue(field.Value.Trim(), out var file)) field.AttachFile(file, field.Value.Trim());
            }
        }
    }
}
