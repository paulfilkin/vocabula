using System.IO.Compression;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace Vocabula.Terminology.Extraction;

/// <summary>One translatable file of a Studio project in one language: its name, language and SDLXLIFF file.</summary>
/// <param name="Path">Where the SDLXLIFF is: a full path, or for a package the path of its entry in the package.</param>
/// <param name="Exists">Whether the SDLXLIFF is there.  A project copied without its files, or a return package
/// without the source language, lists files that aren't.</param>
public sealed record StudioProjectFile(string Name, string Language, string Path, bool Exists);

/// <summary>
/// A Trados Studio project read for term extraction (#16): a .sdlproj file, or a project package (.sdlppx) or return
/// package (.sdlrpx), which is a zip file holding a .sdlproj and its files.  Read-only; nothing in it is changed and
/// packages are not unpacked.  Each translatable file's newest SDLXLIFF version is used, in each language.
/// </summary>
public sealed class StudioProject
{
    private readonly string? _package;

    private StudioProject(string path, string? package, string name, string sourceLanguage, IReadOnlyList<string> targetLanguages, IReadOnlyList<StudioProjectFile> files)
    {
        Path = path;
        _package = package;
        Name = name;
        SourceLanguage = sourceLanguage;
        TargetLanguages = targetLanguages;
        Files = files;
    }

    /// <summary>The .sdlproj file, or the package.</summary>
    public string Path { get; }

    /// <summary>The project's name: the .sdlproj file's name without its extension.</summary>
    public string Name { get; }

    public string SourceLanguage { get; }
    public IReadOnlyList<string> TargetLanguages { get; }

    /// <summary>The translatable files, in every language the project lists them in.</summary>
    public IReadOnlyList<StudioProjectFile> Files { get; }

    /// <summary>Opens a .sdlproj, .sdlppx or .sdlrpx file.</summary>
    public static StudioProject Open(string path)
    {
        SourceFiles.MustExist(path);
        return SourceFiles.KindOf(path) switch
        {
            SourceKind.StudioProject => OpenProject(path),
            SourceKind.StudioPackage => OpenPackage(path),
            _ => throw new SourceException(SourceError.NotASource, path),
        };
    }

    private static StudioProject OpenProject(string path)
    {
        XDocument doc;
        try
        {
            using var stream = File.OpenRead(path);
            doc = Load(stream);
        }
        catch (XmlException e) { throw new SourceException(SourceError.Unreadable, [path, e.Message], e); }
        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!;
        return FromDocument(doc, path, null, physical =>
        {
            var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, physical));
            return (full, File.Exists(full));
        });
    }

    private static StudioProject OpenPackage(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var projectEntry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".sdlproj", StringComparison.OrdinalIgnoreCase))
                ?? throw new SourceException(SourceError.NoProjectInPackage, path);
            XDocument doc;
            using (var stream = projectEntry.Open()) doc = Load(stream);
            var prefix = EntryFolder(projectEntry.FullName);
            var entries = zip.Entries.Select(e => e.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var project = FromDocument(doc, path, path, physical =>
            {
                var entry = prefix + physical.Replace('\\', '/');
                return (entry, entries.Contains(entry));
            });
            return new StudioProject(path, path, System.IO.Path.GetFileNameWithoutExtension(projectEntry.Name), project.SourceLanguage, project.TargetLanguages, project.Files);
        }
        catch (InvalidDataException e) { throw new SourceException(SourceError.Unreadable, [path, e.Message], e); }
        catch (XmlException e) { throw new SourceException(SourceError.Unreadable, [path, e.Message], e); }
    }

    private static string EntryFolder(string entry)
    {
        var slash = entry.LastIndexOf('/');
        return slash < 0 ? "" : entry[..(slash + 1)];
    }

    private static StudioProject FromDocument(XDocument doc, string path, string? package, Func<string, (string Path, bool Exists)> locate)
    {
        var root = doc.Root ?? throw new SourceException(SourceError.Unreadable, path, "empty");
        var directions = root.Element("LanguageDirections")?.Elements("LanguageDirection").ToList() ?? [];
        var source = directions.Select(d => (string?)d.Attribute("SourceLanguageCode")).FirstOrDefault(c => !string.IsNullOrEmpty(c)) ?? "";
        var targets = directions.Select(d => (string?)d.Attribute("TargetLanguageCode")).OfType<string>()
            .Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var files = new List<StudioProjectFile>();
        foreach (var file in root.Element("ProjectFiles")?.Elements("ProjectFile") ?? [])
        {
            if ((string?)file.Attribute("Role") != "Translatable") continue;
            var name = (string?)file.Attribute("Name") ?? "";
            foreach (var languageFile in file.Descendants("LanguageFile"))
            {
                var language = (string?)languageFile.Attribute("LanguageCode") ?? "";
                // The newest version that is an SDLXLIFF: a later version can be the translated original.
                var newest = languageFile.Descendants("FileVersion")
                    .Where(v => ((string?)v.Attribute("FileName"))?.EndsWith(".sdlxliff", StringComparison.OrdinalIgnoreCase) == true)
                    .OrderByDescending(v => (int?)v.Attribute("VersionNumber") ?? 0)
                    .FirstOrDefault();
                if ((string?)newest?.Attribute("PhysicalPath") is not { Length: > 0 } physical) continue;
                var (where, exists) = locate(physical);
                files.Add(new StudioProjectFile(name, language, where, exists));
            }
        }
        return new StudioProject(path, package, System.IO.Path.GetFileNameWithoutExtension(path), source, targets, files);
    }

    /// <summary>
    /// The project's segments for term extraction: with a target language, its files in that language, each segment
    /// with its translation; without one, the files of the first target language that has them, read for their
    /// source only (Studio's source-language copies aren't segmented), or the source-language files where the
    /// project has no target files.  Files that aren't there are
    /// skipped (see <see cref="StudioProjectFile.Exists"/>).
    /// </summary>
    public IEnumerable<SourceSegment> Segments(string? targetLanguage = null)
    {
        var files = targetLanguage is not null
            ? FilesIn(targetLanguage)
            : TargetLanguages.Select(FilesIn).FirstOrDefault(f => f.Count > 0) ?? FilesIn(SourceLanguage);
        foreach (var file in files)
        {
            if (!file.Exists) continue;
            foreach (var segment in OpenFile(file))
                yield return targetLanguage is null && segment.Target is not null ? segment with { Target = null } : segment;
        }
    }

    private List<StudioProjectFile> FilesIn(string language) =>
        Files.Where(f => f.Exists && string.Equals(f.Language, language, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>One file's segments, its name as the document.</summary>
    public IEnumerable<SourceSegment> OpenFile(StudioProjectFile file)
    {
        if (_package is null) return SdlxliffReader.Read(file.Path, file.Name);
        var package = _package;
        return SdlxliffReader.Read(() => PackageEntry(package, file.Path), package + "|" + file.Path, file.Name);
    }

    /// <summary>A package entry's stream, which closes the package when it is disposed.</summary>
    private static Stream PackageEntry(string package, string entryName)
    {
        var zip = ZipFile.OpenRead(package);
        try
        {
            var entry = zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, entryName, StringComparison.OrdinalIgnoreCase))
                ?? throw new SourceException(SourceError.NotFound, package + "|" + entryName);
            return new OwningStream(entry.Open(), zip);
        }
        catch
        {
            zip.Dispose();
            throw;
        }
    }

    private static XDocument Load(Stream stream)
    {
        using var reader = XmlReader.Create(stream, SdlxliffReader.Settings);
        return XDocument.Load(reader);
    }

    /// <summary>A stream that disposes something else with itself: here the zip file an entry was opened from.</summary>
    private sealed class OwningStream(Stream inner, IDisposable owner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                owner.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

/// <summary>A project in a Studio version's projects list.</summary>
/// <param name="Path">The full path of its .sdlproj file.</param>
/// <param name="Status">The status Studio gives it (Started, Completed…), as Studio spells it, or empty.</param>
public sealed record StudioProjectInfo(string Name, string Path, string Status, DateTime? CreatedAt, bool Exists);

/// <summary>A Studio version's projects: the version's settings folder name (Studio19…), its projects folder and list.</summary>
public sealed record StudioProjectList(string Version, string Folder, IReadOnlyList<StudioProjectInfo> Projects);

/// <summary>
/// Finds the Trados Studio projects on this computer (#16), without Studio: each installed version's settings
/// folder (%APPDATA%\Trados\Trados Studio\Studio&lt;n&gt;) has a ProjectProviders.json that names its projects folder,
/// whose projects.xml lists the projects.  A version without that file is looked for in the Documents folder, as
/// Studio &lt;year&gt;\Projects.  Projects can also be found by scanning a chosen folder for .sdlproj files.
/// </summary>
public static class StudioProjects
{
    /// <summary>The projects of every Studio version on this computer, newest version first.</summary>
    public static IReadOnlyList<StudioProjectList> Installed() => Installed(
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Trados", "Trados Studio"),
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));

    /// <summary>The projects of every Studio version with its settings in <paramref name="settingsRoot"/>.</summary>
    public static IReadOnlyList<StudioProjectList> Installed(string settingsRoot, string documents)
    {
        var lists = new List<StudioProjectList>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(settingsRoot))
        {
            foreach (var versionFolder in Directory.GetDirectories(settingsRoot, "Studio*")
                         .OrderByDescending(f => VersionNumber(System.IO.Path.GetFileName(f))))
            {
                var folder = ProjectsFolder(System.IO.Path.Combine(versionFolder, "ProjectProviders.json"));
                if (folder is null || !seen.Add(System.IO.Path.GetFullPath(folder))) continue;
                lists.Add(new StudioProjectList(System.IO.Path.GetFileName(versionFolder), folder, ReadList(folder)));
            }
        }
        // Versions without ProjectProviders.json keep their projects in Documents\Studio <year>\Projects.
        if (Directory.Exists(documents))
        {
            foreach (var studio in Directory.GetDirectories(documents, "Studio 20*").OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var folder = System.IO.Path.Combine(studio, "Projects");
                if (!File.Exists(System.IO.Path.Combine(folder, "projects.xml")) || !seen.Add(System.IO.Path.GetFullPath(folder))) continue;
                lists.Add(new StudioProjectList(System.IO.Path.GetFileName(studio), folder, ReadList(folder)));
            }
        }
        return lists;
    }

    /// <summary>A cloud project with only its metadata here: no folder, or a folder with no language folders in it.</summary>
    private static bool CloudOnly(string projectFile)
    {
        var folder = System.IO.Path.GetDirectoryName(projectFile);
        try
        {
            return folder is null || !Directory.Exists(folder) || !Directory.EnumerateDirectories(folder).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static int VersionNumber(string folderName) =>
        int.TryParse(folderName.AsSpan("Studio".Length), out var n) ? n : 0;

    /// <summary>The projects folder a ProjectProviders.json names, or null where there is no file or folder.</summary>
    internal static string? ProjectsFolder(string providersFile)
    {
        if (!File.Exists(providersFile)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(providersFile));
            var providers = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : [doc.RootElement];
            foreach (var provider in providers)
                if (provider.ValueKind == JsonValueKind.Object && provider.TryGetProperty("LocalDataFolder", out var f)
                    && f.GetString() is { Length: > 0 } folder && Directory.Exists(folder))
                    return folder;
        }
        catch (JsonException) { }
        catch (IOException) { }
        return null;
    }

    /// <summary>
    /// The projects a projects folder's projects.xml lists (empty where it has none or can't be read), leaving out the
    /// Trados Cloud projects Studio lists while signed in whose files aren't on this computer (#9): those marked with a
    /// <c>LanguageCloudLocation</c> whose folder holds nothing but the project file.
    /// </summary>
    public static IReadOnlyList<StudioProjectInfo> ReadList(string projectsFolder)
    {
        var file = System.IO.Path.Combine(projectsFolder, "projects.xml");
        if (!File.Exists(file)) return [];
        XDocument doc;
        try
        {
            using var stream = File.OpenRead(file);
            using var reader = XmlReader.Create(stream, SdlxliffReader.Settings);
            doc = XDocument.Load(reader);
        }
        catch (XmlException) { return []; }
        catch (IOException) { return []; }

        var projects = new List<StudioProjectInfo>();
        foreach (var item in doc.Descendants("ProjectListItem"))
        {
            if ((string?)item.Attribute("ProjectFilePath") is not { Length: > 0 } relative) continue;
            var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(projectsFolder, relative));
            var info = item.Element("ProjectInfo");
            if ((string?)info?.Attribute("LanguageCloudLocation") is { Length: > 0 } && CloudOnly(path)) continue;
            var name = (string?)info?.Attribute("Name") is { Length: > 0 } n ? n : System.IO.Path.GetFileNameWithoutExtension(path);
            DateTime? created = DateTime.TryParse((string?)info?.Attribute("CreatedAt"), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out var c) ? c : null;
            projects.Add(new StudioProjectInfo(name, path, (string?)info?.Attribute("Status") ?? "", created, File.Exists(path)));
        }
        return projects;
    }

    /// <summary>Every .sdlproj file in a folder and the folders under it, for projects no projects list names.</summary>
    public static IEnumerable<string> Scan(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*.sdlproj", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
            : [];
}
