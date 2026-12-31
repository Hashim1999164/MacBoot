using System.Buffers.Binary;
using System.Security.Cryptography;
using MacBoot.Core;

namespace MacBoot.Packages.Images;

/// <summary>
/// Apple's list of checksums for a disk image, one per 10 MiB chunk. A Mac's kernel checks BaseSystem.dmg against it
/// and refuses to start if it doesn't match, so MacBoot checks it first. Apple's
/// list of installers has the same kind of file for each package. Layout from bsd/kern/chunklist.h in Apple's
/// published XNU source.
/// </summary>
public sealed class Chunklist
{
    private const uint Magic = 0x4C4B4E43; // "CNKL"
    private const int HeaderSize = 36;
    private const int EntrySize = 36;
    private readonly (int Size, byte[] Hash)[] _chunks;

    public Chunklist(byte[] data)
    {
        if (data.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(data) != Magic || BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4)) != HeaderSize)
        {
            throw new InvalidDataException("This isn't a chunk list.");
        }

        var count = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(12));
        var start = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(20));
        if (start > (ulong)data.Length || count == 0 || count > ((ulong)data.Length - start) / EntrySize)
        {
            throw new InvalidDataException("The chunk list is damaged.");
        }

        _chunks = new (int, byte[])[count];
        for (var i = 0; i < _chunks.Length; i++)
        {
            var entry = data.AsSpan((int)start + i * EntrySize, EntrySize);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(entry);
            _chunks[i] = size is > 0 and <= 64 << 20 ? ((int)size, entry[4..].ToArray()) : throw new InvalidDataException("The chunk list is damaged.");
            ImageSize += size;
        }
    }

    public long ImageSize { get; }

    /// <summary>The size and the SHA-256 checksum of each chunk, in the order in which they follow each other.</summary>
    public IReadOnlyList<(int Size, byte[] Hash)> Chunks => _chunks;

    /// <summary>Takes ownership of <paramref name="image"/> and checks each chunk as it goes past.</summary>
    public Stream Check(Stream image, string name) => new ChunkStream(image, _chunks, name);

    private sealed class ChunkStream(Stream image, (int Size, byte[] Hash)[] chunks, string name) : ReadOnlyStream
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private int _chunk;
        private int _filled;

        public override int Read(Span<byte> buffer)
        {
            var count = image.Read(buffer);
            if (count == 0)
            {
                return buffer.Length == 0 || _chunk == chunks.Length ? 0 : throw Mismatch();
            }

            for (var data = buffer[..count]; data.Length > 0;)
            {
                if (_chunk == chunks.Length)
                {
                    throw Mismatch();
                }

                var part = Math.Min(data.Length, chunks[_chunk].Size - _filled);
                _hash.AppendData(data[..part]);
                _filled += part;
                data = data[part..];
                if (_filled == chunks[_chunk].Size)
                {
                    if (!_hash.GetHashAndReset().AsSpan().SequenceEqual(chunks[_chunk].Hash))
                    {
                        throw Mismatch();
                    }

                    (_chunk, _filled) = (_chunk + 1, 0);
                }
            }

            return count;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _hash.Dispose();
                image.Dispose();
            }

            base.Dispose(disposing);
        }

        private InvalidDataException Mismatch() => new($"\"{name}\" doesn't match Apple's chunk list.");
    }
}
