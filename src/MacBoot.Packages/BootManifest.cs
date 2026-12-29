using System.Formats.Asn1;

namespace MacBoot.Packages;

/// <summary>
/// Reads the SHA-384 digests out of an "im4m" boot manifest, the file Apple signs so that Macs with a T2 chip know
/// which boot files to accept. MacBoot can't check Apple's signature on it, but comparing digests proves that the
/// files it is about to write are the ones Apple meant for this job.
/// </summary>
public static class BootManifest
{
    /// <summary>The booter (bootbase.efi).</summary>
    public const string Booter = "efbb";

    /// <summary>The kernel (BootKernelExtensions.kc).</summary>
    public const string Kernel = "mkrn";

    /// <summary>The list of programs the recovery system may run.</summary>
    public const string TrustCache = "xbtc";

    public static Dictionary<string, byte[]> ReadDigests(byte[] manifest)
    {
        try
        {
            var outer = new AsnReader(manifest, AsnEncodingRules.DER).ReadSequence();
            if (outer.ReadCharacterString(UniversalTagNumber.IA5String) != "IM4M")
            {
                throw new InvalidDataException("This isn't a boot manifest.");
            }

            outer.ReadInteger();
            var (name, body) = ReadNamed(outer.ReadSetOf(skipSortOrderValidation: true));
            if (name != "MANB")
            {
                throw new InvalidDataException("The boot manifest is damaged.");
            }

            var digests = new Dictionary<string, byte[]>();
            for (var components = body.ReadSetOf(skipSortOrderValidation: true); components.HasData;)
            {
                var (component, properties) = ReadNamed(components);
                for (var set = properties.ReadSetOf(skipSortOrderValidation: true); set.HasData;)
                {
                    var (property, value) = ReadNamed(set);
                    if (property == "DGST")
                    {
                        digests[component] = value.ReadOctetString();
                    }
                }
            }

            return digests;
        }
        catch (AsnContentException error)
        {
            throw new InvalidDataException("The boot manifest is damaged.", error);
        }
    }

    /// <summary>Every item is wrapped in a private tag and holds its four-letter name followed by its value.</summary>
    private static (string Name, AsnReader Value) ReadNamed(AsnReader reader)
    {
        var item = reader.ReadSequence(reader.PeekTag()).ReadSequence();
        return (item.ReadCharacterString(UniversalTagNumber.IA5String), item);
    }
}
