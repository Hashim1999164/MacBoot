using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using MacBoot.Core;

namespace MacBoot.Packages.Compression;

/// <summary>
/// Reads Apple's "pbzx" container: a block size, then blocks that are each an independent .xz stream or plain bytes.
/// Because the blocks are independent, several are decoded at once and handed out in order.
/// </summary>
public sealed class PbzxStream : ReadOnlyStream
{
    private const int MaxBlockSize = 64 << 20;
    private const int MaxMemory = 96 << 20;
    private static readonly ConcurrentBag<XzDecoder> Decoders = [];
    private readonly Stream _source;
    private readonly Queue<Task<Block>> _ahead = new();
    private readonly int _blockSize;
    private readonly int _maxAhead;
    private Block _current;
    private int _position;
    private bool _ended;

    /// <summary>Takes ownership of <paramref name="source"/>.</summary>
    public PbzxStream(Stream source)
    {
        _source = source;
        Span<byte> header = stackalloc byte[12];
        source.ReadExactly(header);
        var blockSize = BinaryPrimitives.ReadUInt64BigEndian(header[4..]);
        if (!header.StartsWith(Magic) || blockSize is 0 or > MaxBlockSize)
        {
            throw new InvalidDataException("This isn't a pbzx archive.");
        }

        _blockSize = (int)blockSize;
        _maxAhead = Math.Clamp(MaxMemory / 2 / _blockSize, 1, Environment.ProcessorCount * 2);
    }

    public static ReadOnlySpan<byte> Magic => "pbzx"u8;

    public override int Read(Span<byte> buffer)
    {
        while (_position == _current.Length)
        {
            Release(_current);
            (_current, _position) = (default, 0);
            FillAhead();
            if (!_ahead.TryDequeue(out var next))
            {
                return 0;
            }

            _current = next.GetAwaiter().GetResult();
        }

        var count = Math.Min(buffer.Length, _current.Length - _position);
        _current.Bytes.AsSpan(_position, count).CopyTo(buffer);
        _position += count;
        return count;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            // Let running workers finish so their buffers go back to the pool. Their errors no longer matter: whoever
            // is closing the stream has either read everything already or is dealing with an earlier error.
            foreach (var task in _ahead)
            {
                ((IAsyncResult)task).AsyncWaitHandle.WaitOne();
                if (task.IsCompletedSuccessfully)
                {
                    Release(task.Result);
                }
            }

            _ahead.Clear();
            Release(_current);
            (_current, _position) = (default, 0);
            _source.Dispose();
        }

        base.Dispose(disposing);
    }

    private void FillAhead()
    {
        Span<byte> header = stackalloc byte[16];
        while (!_ended && _ahead.Count < _maxAhead)
        {
            var got = _source.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
            if (got == 0)
            {
                _ended = true;
                return;
            }

            var unpacked = BinaryPrimitives.ReadUInt64BigEndian(header);
            var packed = BinaryPrimitives.ReadUInt64BigEndian(header[8..]);
            if (got < header.Length || unpacked == 0 || unpacked > (ulong)_blockSize || packed == 0 || packed > unpacked)
            {
                throw new InvalidDataException("A compressed block is damaged.");
            }

            var input = ArrayPool<byte>.Shared.Rent((int)packed);
            _source.ReadExactly(input.AsSpan(0, (int)packed));
            _ahead.Enqueue(packed == unpacked
                ? Task.FromResult(new Block(input, (int)unpacked))
                : Task.Run(() => Unpack(input, (int)packed, (int)unpacked)));
        }
    }

    private static Block Unpack(byte[] input, int packed, int unpacked)
    {
        var output = ArrayPool<byte>.Shared.Rent(unpacked);
        if (!Decoders.TryTake(out var decoder))
        {
            decoder = new XzDecoder();
        }

        decoder.Decode(input.AsSpan(0, packed), output.AsSpan(0, unpacked));
        Decoders.Add(decoder);
        ArrayPool<byte>.Shared.Return(input);
        return new Block(output, unpacked);
    }

    private static void Release(Block block)
    {
        if (block.Bytes is not null)
        {
            ArrayPool<byte>.Shared.Return(block.Bytes);
        }
    }

    private readonly record struct Block(byte[] Bytes, int Length);
}
