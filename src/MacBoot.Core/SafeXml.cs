using System.Xml;
using System.Xml.Linq;

namespace MacBoot.Core;

/// <summary>
/// The only place XML is read. Files from a package are untrusted, so no DTD is ever processed (that's how "billion
/// laughs" files exhaust memory), nothing outside the document is ever loaded, and deep nesting is refused.
/// </summary>
public static class SafeXml
{
    private const long MaxCharacters = 64 << 20;
    private const int MaxDepth = 128;

    public enum Doctype
    {
        /// <summary>A document with a DOCTYPE line is refused.</summary>
        Refuse,

        /// <summary>The DOCTYPE line that starts every Apple property list is skipped without being processed.</summary>
        Ignore,
    }

    /// <summary>Loads a document that's already in memory. Throws <see cref="InvalidDataException"/> if anything is wrong with it.</summary>
    public static XElement Load(byte[] xml, Doctype doctype)
    {
        try
        {
            // XDocument walks up to the root for every element it adds. With a million levels that takes hours, so the
            // depth is checked first by a reader that builds nothing.
            using (var reader = CreateReader(xml, doctype))
            {
                while (reader.Read())
                {
                    if (reader.Depth > MaxDepth)
                    {
                        throw new InvalidDataException("The document is nested too deeply.");
                    }
                }
            }

            using (var reader = CreateReader(xml, doctype))
            {
                return XDocument.Load(reader).Root ?? throw new InvalidDataException("The document is empty.");
            }
        }
        catch (XmlException error)
        {
            throw new InvalidDataException("The document isn't valid XML.", error);
        }
    }

    private static XmlReader CreateReader(byte[] xml, Doctype doctype) => XmlReader.Create(new MemoryStream(xml), new XmlReaderSettings
    {
        DtdProcessing = doctype == Doctype.Ignore ? DtdProcessing.Ignore : DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = MaxCharacters,
        CloseInput = true,
    });
}
