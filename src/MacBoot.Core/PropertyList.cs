using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace MacBoot.Core;

/// <summary>
/// Reads and writes the XML form of Apple's property lists. A dictionary becomes <see cref="Dictionary{TKey,TValue}"/>,
/// an array becomes <see cref="List{T}"/>, and the rest become string, long, double, bool, DateTime or byte[].
/// </summary>
public static class PropertyList
{
    private const int MaxDepth = 64;

    public static Dictionary<string, object> ReadDictionary(byte[] xml) =>
        Read(xml) as Dictionary<string, object> ?? throw new InvalidDataException("The property list isn't a dictionary.");

    public static object Read(byte[] xml)
    {
        try
        {
            var root = SafeXml.Load(xml, SafeXml.Doctype.Ignore);
            if (root.Name.LocalName != "plist" || root.Elements().Count() != 1)
            {
                throw new InvalidDataException("This isn't a property list.");
            }

            return Parse(root.Elements().Single(), 0);
        }
        catch (Exception error) when (error is FormatException or OverflowException)
        {
            throw new InvalidDataException("The property list is damaged.", error);
        }
    }

    public static byte[] Write(IEnumerable<KeyValuePair<string, string>> strings)
    {
        var text = new StringBuilder("""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>

            """.ReplaceLineEndings("\n"));
        foreach (var (key, value) in strings)
        {
            text.Append($"\t{new XElement("key", key)}\n\t{new XElement("string", value)}\n");
        }

        return Encoding.UTF8.GetBytes(text.Append("</dict>\n</plist>\n").ToString());
    }

    private static object Parse(XElement element, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new InvalidDataException("The property list is nested too deeply.");
        }

        return element.Name.LocalName switch
        {
            "dict" => ParseDictionary(element, depth),
            "array" => element.Elements().Select(item => Parse(item, depth + 1)).ToList(),
            "string" => element.Value,
            "integer" => ParseInteger(element.Value.Trim()),
            "real" => double.Parse(element.Value, CultureInfo.InvariantCulture),
            "true" => true,
            "false" => false,
            "date" => DateTime.Parse(element.Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal),
            "data" => Convert.FromBase64String(element.Value),
            var other => throw new InvalidDataException($"The property list contains an unknown \"{other}\" value."),
        };
    }

    private static Dictionary<string, object> ParseDictionary(XElement element, int depth)
    {
        var result = new Dictionary<string, object>();
        string? key = null;
        foreach (var child in element.Elements())
        {
            if (key is null)
            {
                key = child.Name.LocalName == "key" ? child.Value : throw new InvalidDataException("The property list is damaged.");
            }
            else
            {
                result[key] = Parse(child, depth + 1);
                key = null;
            }
        }

        return key is null ? result : throw new InvalidDataException("The property list is damaged.");
    }

    // Values above long.MaxValue exist (unsigned identifiers) but MacBoot never needs one, so they stay text.
    private static object ParseInteger(string text) =>
        text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? long.Parse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
        : long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value
        : ulong.Parse(text, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
}
