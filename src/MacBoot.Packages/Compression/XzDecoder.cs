using System.Buffers.Binary;
using System.Security.Cryptography;
using MacBoot.Core;

namespace MacBoot.Packages.Compression;

/// <summary>
/// Decodes one complete .xz stream held in memory, checking every checksum the format has. Only the LZMA2 filter is
/// supported, because that's all Apple's packages use. Format: https://tukaani.org/xz/xz-file-format.txt
/// </summary>
public sealed class XzDecoder
{
    private const int HeaderLength = 12;
    private readonly Lzma2Decoder _lzma = new();

    public static ReadOnlySpan<byte> Magic => [0xFD, (byte)'7', (byte)'z', (byte)'X', (byte)'Z', 0x00];

    /// <summary>Fills <paramref name="output"/> exactly, or throws <see cref="InvalidDataException"/>.</summary>
    public void Decode(ReadOnlySpan<byte> input, Span<byte> output)
    {
        if (input.Length < 2 * HeaderLength || !input.StartsWith(Magic) || input[6] != 0 || !ChecksumMatches(input.Slice(6, 2), input[8..]))
        {
            throw Damaged();
        }

        var checkType = input[7];
        var checkSize = checkType switch
        {
            0x00 => 0,
            0x01 => 4,
            0x04 => 8,
            0x0A => 32,
            _ => throw new InvalidDataException($"Compressed data uses an unknown check type ({checkType:X2})."),
        };
        var position = HeaderLength;
        var written = 0;
        var blocks = new List<(long Unpadded, long Unpacked)>();
        while (input[position] != 0)
        {
            var start = position;
            var (packed, unpacked, dictionary) = ReadBlockHeader(input, ref position);
            if (unpacked < 0)
            {
                // Without a declared size, the block can only be the last one and has to fill the rest.
                unpacked = output.Length - written;
            }

            if (unpacked > output.Length - written)
            {
                throw Damaged();
            }

            var target = output.Slice(written, (int)unpacked);
            var used = _lzma.Decode(input[position..], target, dictionary);
            if (packed >= 0 && packed != used)
            {
                throw Damaged();
            }

            position += used;
            var unpadded = position - start + checkSize;
            SkipPadding(input, ref position, start);
            CheckContents(checkType, target, Slice(input, position, checkSize));
            position += checkSize;
            written += (int)unpacked;
            blocks.Add((unpadded, unpacked));
            Slice(input, position, 1);
        }

        var indexSize = CheckIndex(input, position, blocks);
        CheckFooter(input[(position + indexSize)..], input.Slice(6, 2), indexSize);
        if (written != output.Length)
        {
            throw Damaged();
        }
    }

    private static (long Packed, long Unpacked, uint Dictionary) ReadBlockHeader(ReadOnlySpan<byte> input, ref int position)
    {
        var header = Slice(input, position, (input[position] + 1) * 4);
        var body = header[..^4];
        if (!ChecksumMatches(body, header[^4..]) || (body[1] & 0x3F) != 0)
        {
            // A non-zero filter count or a reserved bit. Apple's files only ever use a single LZMA2 filter.
            throw new InvalidDataException("Compressed data uses features MacBoot doesn't support, or is damaged.");
        }

        var at = 2;
        var packed = (body[1] & 0x40) != 0 ? ReadNumber(body, ref at) : -1;
        var unpacked = (body[1] & 0x80) != 0 ? ReadNumber(body, ref at) : -1;
        if (ReadNumber(body, ref at) != 0x21 || ReadNumber(body, ref at) != 1 || at >= body.Length || body[at] > 40)
        {
            throw new InvalidDataException("Compressed data uses features MacBoot doesn't support, or is damaged.");
        }

        var size = body[at++];
        if (body[at..].ContainsAnyExcept((byte)0))
        {
            throw Damaged();
        }

        position += header.Length;
        return (packed, unpacked, size == 40 ? uint.MaxValue : (2u | (size & 1u)) << (size / 2 + 11));
    }

    private static int CheckIndex(ReadOnlySpan<byte> input, int start, List<(long Unpadded, long Unpacked)> blocks)
    {
        var position = start + 1;
        if (ReadNumber(input, ref position) != blocks.Count)
        {
            throw Damaged();
        }

        foreach (var (unpadded, unpacked) in blocks)
        {
            if (ReadNumber(input, ref position) != unpadded || ReadNumber(input, ref position) != unpacked)
            {
                throw Damaged();
            }
        }

        SkipPadding(input, ref position, start);
        return ChecksumMatches(input[start..position], Slice(input, position, 4)) ? position + 4 - start : throw Damaged();
    }

    private static void CheckFooter(ReadOnlySpan<byte> footer, ReadOnlySpan<byte> flags, int indexSize)
    {
        if (footer.Length != HeaderLength || !footer[10..].SequenceEqual("YZ"u8) || !footer.Slice(8, 2).SequenceEqual(flags)
            || !ChecksumMatches(footer.Slice(4, 6), footer) || (BinaryPrimitives.ReadUInt32LittleEndian(footer[4..]) + 1L) * 4 != indexSize)
        {
            throw Damaged();
        }
    }

    private static void CheckContents(byte type, ReadOnlySpan<byte> data, ReadOnlySpan<byte> expected)
    {
        var matches = type switch
        {
            0x01 => Crc32.Compute(data) == BinaryPrimitives.ReadUInt32LittleEndian(expected),
            0x04 => Crc64.Compute(data) == BinaryPrimitives.ReadUInt64LittleEndian(expected),
            0x0A => SHA256.HashData(data).AsSpan().SequenceEqual(expected),
            _ => true,
        };
        if (!matches)
        {
            throw Damaged();
        }
    }

    /// <summary>Numbers are stored seven bits at a time, lowest first, in at most nine bytes.</summary>
    private static long ReadNumber(ReadOnlySpan<byte> data, ref int position)
    {
        long value = 0;
        for (var i = 0; i < 9; i++)
        {
            var next = Slice(data, position++, 1)[0];
            value |= (long)(next & 0x7F) << (7 * i);
            if ((next & 0x80) == 0)
            {
                return value;
            }
        }

        throw Damaged();
    }

    private static void SkipPadding(ReadOnlySpan<byte> input, ref int position, int start)
    {
        while ((position - start) % 4 != 0)
        {
            if (Slice(input, position++, 1)[0] != 0)
            {
                throw Damaged();
            }
        }
    }

    private static bool ChecksumMatches(ReadOnlySpan<byte> data, ReadOnlySpan<byte> expected) =>
        expected.Length >= 4 && Crc32.Compute(data) == BinaryPrimitives.ReadUInt32LittleEndian(expected);

    private static ReadOnlySpan<byte> Slice(ReadOnlySpan<byte> data, int start, int length) =>
        length <= data.Length - start ? data.Slice(start, length) : throw new InvalidDataException("Compressed data ends too early.");

    private static InvalidDataException Damaged() => new("Compressed data is damaged.");
}
