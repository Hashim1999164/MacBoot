using System.Buffers.Binary;
using System.Security.Cryptography;
using MacBoot.Core;
using MacBoot.Packages.Compression;

namespace MacBoot.Packages.Images;

/// <summary>
/// From macOS 12, the recovery system is stored as a "BXDIFF50" patch. For a full installer the patch starts from
/// nothing, so its list of instructions is empty and what's left is the whole image, compressed as pbzx. Apple doesn't
/// document this; docs/FEASIBILITY.md lists the packages it was checked on.
/// </summary>
public static class WrappedImage
{
    private const int HeaderSize = 60;

    /// <summary>The size of the finished image, read from the start of the wrapper.</summary>
    public static long ReadSize(Stream wrapped) => ReadHeader(wrapped).Size;

    /// <summary>Takes ownership of <paramref name="wrapped"/>. Reading to the end checks the image against its SHA-1.</summary>
    public static Stream Open(Stream wrapped, long wrappedLength, string name)
    {
        var (size, extra, hash) = ReadHeader(wrapped);
        return extra == wrappedLength - HeaderSize
            ? CheckedStream.WithHash(new PbzxStream(wrapped), size, name, HashAlgorithmName.SHA1, hash)
            : throw new InvalidDataException($"\"{name}\" is cut short.");
    }

    private static (long Size, long Extra, byte[] Hash) ReadHeader(Stream wrapped)
    {
        Span<byte> header = stackalloc byte[HeaderSize];
        wrapped.ReadExactly(header);
        if (!header.StartsWith("BXDIFF50"u8))
        {
            throw new InvalidDataException("This isn't a wrapped disk image.");
        }

        var size = BinaryPrimitives.ReadInt64LittleEndian(header[16..]);
        var control = BinaryPrimitives.ReadInt64LittleEndian(header[24..]);
        var extra = BinaryPrimitives.ReadInt64LittleEndian(header[32..]);
        return control == 0 && size > 0 && extra > 0
            ? (size, extra, header.Slice(40, 20).ToArray())
            : throw new InvalidDataException("The recovery system is an update for another image, not a complete one.");
    }
}
