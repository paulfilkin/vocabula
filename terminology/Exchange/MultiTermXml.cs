using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Terminology.Exchange;

/// <summary>
/// MultiTerm XML, the exchange format Trados Studio and MultiTerm import and export (#81, TDD 9.15): an <c>mtf</c> root
/// holding one <c>conceptGrp</c> per entry, the entries' own XML in its long form.  Multimedia files go in a folder beside
/// the file, <c>media_&lt;file name&gt;</c>, each under the name its field holds, as Studio writes them.  Research:
/// Docs/Research/TTB_Format_Findings.md 4.2 and 4.3.
/// </summary>
public static class MultiTermXml
{
    /// <summary>The folder beside a MultiTerm XML file that holds its multimedia files.</summary>
    public static string MediaFolder(string path) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? "", "media_" + Path.GetFileNameWithoutExtension(path));

    /// <summary>
    /// The <c>conceptGrp</c> elements of a MultiTerm XML file, one at a time, without DTDs or external resources.
    /// Refused with <see cref="TermbaseError.ImportNotMultiTermXml"/> when the root isn't <c>mtf</c>, and with
    /// <see cref="TermbaseError.ImportUnreadable"/> when the file isn't XML.
    /// </summary>
    public static IEnumerable<XElement> ReadConcepts(string path)
    {
        var name = Path.GetFileName(path);
        using var reader = Open(path);
        while (Next(reader, name) is { } concept)
            yield return concept;
    }

    private static XmlReader Open(string path)
    {
        var name = Path.GetFileName(path);
        XmlReader? reader = null;
        try
        {
            reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreWhitespace = false });
            reader.MoveToContent();
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "mtf")
                throw new TermbaseException(TermbaseError.ImportNotMultiTermXml, name);
            return reader;
        }
        catch (XmlException ex)
        {
            reader?.Dispose();
            throw new TermbaseException(TermbaseError.ImportUnreadable, [name, ex.Message], ex);
        }
        catch
        {
            reader?.Dispose();
            throw;
        }
    }

    /// <summary>The next conceptGrp, or null at the end of the file.</summary>
    private static XElement? Next(XmlReader reader, string name)
    {
        try
        {
            while (!reader.EOF)
            {
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "conceptGrp")
                    return (XElement)XNode.ReadFrom(reader);
                reader.Read();
            }
            return null;
        }
        catch (XmlException ex)
        {
            throw new TermbaseException(TermbaseError.ImportUnreadable, [name, ex.Message], ex);
        }
    }

    /// <summary>
    /// Writes entries as MultiTerm XML, as Studio does: UTF-16, an <c>mtf</c> root, each entry in its long form without
    /// the termbase's own <c>multimedia</c> and <c>id</c> attributes, and each stored file in <see cref="MediaFolder"/>
    /// under its field's value (with the file's extension when the value has none).  The file is written beside its
    /// place and then moved there, so a stopped export leaves nothing half written.  Returns the entries and files written.
    /// </summary>
    /// <param name="ids">The entries to write, in this order; every entry when null.</param>
    public static (int Entries, int Files) Write(TtbTermbase termbase, string path, IReadOnlyList<int>? ids = null,
        IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var list = ids ?? termbase.EntryIds();
        var full = Path.GetFullPath(path);
        var temp = full + ".part";
        var media = MediaFolder(full);
        int entries = 0, files = 0;
        try
        {
            var settings = new XmlWriterSettings { Encoding = Encoding.Unicode, Indent = false };
            using (var writer = XmlWriter.Create(temp, settings))
            {
                writer.WriteStartDocument();
                writer.WriteStartElement("mtf");
                foreach (var id in list)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (termbase.GetEntry(id) is not { } entry) continue;
                    foreach (var group in entry.Xml.Descendants("descripGrp").ToList())
                    {
                        if (long.TryParse((string?)group.Attribute("multimedia"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var fileId)
                            && termbase.GetFile((int)fileId) is { } file
                            && group.Element("descrip") is { } descrip)
                        {
                            var fileName = SafeFileName(descrip.Value, file.Extension);
                            if (fileName != descrip.Value) descrip.Value = fileName;
                            Directory.CreateDirectory(media);
                            File.WriteAllBytes(Path.Combine(media, fileName), file.Data);
                            files++;
                        }
                    }
                    foreach (var e in entry.Xml.DescendantsAndSelf())
                    {
                        e.Attribute("multimedia")?.Remove();
                        e.Attribute("id")?.Remove();
                    }
                    entry.Xml.WriteTo(writer);
                    entries++;
                    progress?.Report((double)entries / Math.Max(1, list.Count));
                }
                writer.WriteEndElement();
                writer.WriteEndDocument();
            }
            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
        return (entries, files);
    }

    /// <summary>A multimedia field's value as a file name: no folders or characters Windows refuses, the extension added when missing.</summary>
    private static string SafeFileName(string value, string extension)
    {
        var name = string.Concat(Path.GetFileName(value.Trim()).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        if (name.Length == 0) name = "file";
        if (Path.GetExtension(name).Length == 0 && extension.Length > 0) name += "." + extension.TrimStart('.');
        return name;
    }
}
