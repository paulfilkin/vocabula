using System.Text;
using System.Xml;
using System.Xml.Linq;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Storage;

namespace Vocabula.Terminology.Exchange;

/// <summary>
/// A termbase definition file (<c>.xdt</c>), as MultiTerm saves and loads one (#81, TDD 9.15): the same <c>Output</c>
/// element a termbase stores as its definition.
/// </summary>
public static class Xdt
{
    /// <summary>
    /// Reads a definition file.  Refused with <see cref="TermbaseError.DefinitionUnreadable"/> when it isn't XML or a value
    /// can't be read, and with <see cref="TermbaseError.DefinitionIncomplete"/> when an element every definition has is
    /// missing.
    /// </summary>
    public static TermbaseDefinition Read(string path)
    {
        var name = Path.GetFileName(path);
        try
        {
            using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            return TermbaseDefinition.Load(XElement.Load(reader));
        }
        catch (DefinitionFormatException ex)
        {
            throw new TermbaseException(TermbaseError.DefinitionIncomplete, [name, ex.Element], ex);
        }
        catch (Exception ex) when (ex is XmlException or FormatException)
        {
            throw new TermbaseException(TermbaseError.DefinitionUnreadable, [name, ex.Message], ex);
        }
    }

    /// <summary>Writes a definition file, UTF-8 without a byte order mark.</summary>
    public static void Write(TermbaseDefinition definition, string path)
    {
        var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false };
        using var writer = XmlWriter.Create(path, settings);
        definition.ToXml().WriteTo(writer);
    }
}
