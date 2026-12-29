using System.Buffers.Binary;
using System.Formats.Asn1;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace MacBoot.TestKit;

/// <summary>Writers for the container formats found in Apple's installers, just complete enough for tests.</summary>
internal static class Containers
{
    public static byte[] Zlib(byte[] data)
    {
        var output = new MemoryStream();
        using (var stream = new ZLibStream(output, CompressionLevel.Optimal))
        {
            stream.Write(data);
        }

        return output.ToArray();
    }

    public static byte[] Gzip(byte[] data)
    {
        var output = new MemoryStream();
        using (var stream = new GZipStream(output, CompressionLevel.Optimal))
        {
            stream.Write(data);
        }

        return output.ToArray();
    }

    /// <summary>A pbzx archive whose blocks are stored as they are, which Apple does when compressing gains nothing.</summary>
    public static byte[] Pbzx(byte[] data, int blockSize = 100_000)
    {
        var output = new MemoryStream();
        output.Write("pbzx"u8);
        WriteU64(output, (ulong)blockSize);
        for (var start = 0; start < data.Length; start += blockSize)
        {
            var count = Math.Min(blockSize, data.Length - start);
            WriteU64(output, (ulong)count);
            WriteU64(output, (ulong)count);
            output.Write(data, start, count);
        }

        return output.ToArray();
    }

    public static byte[] Cpio(IEnumerable<(string Path, int Mode, byte[] Data)> entries)
    {
        var output = new MemoryStream();
        var number = 0;
        foreach (var (path, mode, data) in entries.Append(("TRAILER!!!", 0, [])))
        {
            var name = Encoding.UTF8.GetBytes(path + "\0");
            var time = new DateTimeOffset(2026, 1, 17, 3, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
            output.Write(Encoding.ASCII.GetBytes(string.Concat("070707", Octal(0, 6), Octal(number++, 6), Octal(mode, 6), Octal(0, 6), Octal(0, 6), Octal(1, 6),
                Octal(0, 6), Octal(time, 11), Octal(name.Length, 6), Octal(data.Length, 11))));
            output.Write(name);
            output.Write(data);
        }

        output.Write(new byte[(int)(-output.Length & 511)]);
        return output.ToArray();
    }

    public static byte[] Zip(IEnumerable<KeyValuePair<string, byte[]>> files)
    {
        var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create))
        {
            foreach (var (name, data) in files)
            {
                var stored = name.EndsWith(".dmg", StringComparison.Ordinal) || name.EndsWith(".efi", StringComparison.Ordinal);
                using var entry = zip.CreateEntry(name, stored ? CompressionLevel.NoCompression : CompressionLevel.Optimal).Open();
                entry.Write(data);
            }
        }

        return output.ToArray();
    }

    /// <summary>A complete image in a patch wrapper, or with <paramref name="controlSize"/> a real patch, which MacBoot must refuse.</summary>
    public static byte[] WrappedImage(byte[] image, long controlSize = 0)
    {
        var contents = Pbzx(image, 1 << 20);
        var header = new byte[60];
        "BXDIFF50"u8.CopyTo(header);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(16), image.Length);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(24), controlSize);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(32), contents.Length);
        SHA1.HashData(image).CopyTo(header, 40);
        return [.. header, .. contents];
    }

    public static byte[] Chunklist(byte[] image, int chunkSize = 1_000_000)
    {
        var chunks = image.Chunk(chunkSize).ToList();
        var list = new byte[36 + 36 * chunks.Count + 256];
        BinaryPrimitives.WriteUInt32LittleEndian(list, 0x4C4B4E43);
        BinaryPrimitives.WriteUInt32LittleEndian(list.AsSpan(4), 36);
        list[8] = list[9] = list[10] = 1;
        BinaryPrimitives.WriteUInt64LittleEndian(list.AsSpan(12), (ulong)chunks.Count);
        BinaryPrimitives.WriteUInt64LittleEndian(list.AsSpan(20), 36);
        BinaryPrimitives.WriteUInt64LittleEndian(list.AsSpan(28), (ulong)(36 + 36 * chunks.Count));
        for (var i = 0; i < chunks.Count; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(list.AsSpan(36 + 36 * i), (uint)chunks[i].Length);
            SHA256.HashData(chunks[i]).CopyTo(list, 40 + 36 * i);
        }

        return list;
    }

    public static byte[] BootManifest(IEnumerable<(string Component, byte[] Digest)> digests)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteCharacterString(UniversalTagNumber.IA5String, "IM4M");
            writer.WriteInteger(0);
            using (writer.PushSetOf())
            using (Named(writer, "MANB"))
            using (writer.PushSetOf())
            {
                foreach (var (component, digest) in digests.Append(("MANP", null!)))
                {
                    using (Named(writer, component))
                    using (writer.PushSetOf())
                    {
                        if (digest is not null)
                        {
                            using (Named(writer, "DGST"))
                            {
                                writer.WriteOctetString(digest);
                            }
                        }

                        using (Named(writer, "BORD"))
                        {
                            writer.WriteInteger(1);
                        }
                    }
                }
            }

            writer.WriteOctetString(new byte[32]);
        }

        return writer.Encode();
    }

    public static void WriteU64(Stream output, ulong value)
    {
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(bytes, value);
        output.Write(bytes);
    }

    private static string Octal(long value, int digits) => Convert.ToString(value, 8).PadLeft(digits, '0');

    private static Scopes Named(AsnWriter writer, string name)
    {
        var tag = new Asn1Tag(TagClass.Private, (name[0] << 24) | (name[1] << 16) | (name[2] << 8) | name[3], isConstructed: true);
        var outer = writer.PushSequence(tag);
        var inner = writer.PushSequence();
        writer.WriteCharacterString(UniversalTagNumber.IA5String, name);
        return new Scopes(outer, inner);
    }

    private readonly struct Scopes(AsnWriter.Scope outer, AsnWriter.Scope inner) : IDisposable
    {
        public void Dispose()
        {
            inner.Dispose();
            outer.Dispose();
        }
    }
}
