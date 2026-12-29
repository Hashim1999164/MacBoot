using System.Security.Cryptography;

namespace MacBoot.Core;

/// <summary>
/// Passes data through while checking it. The last read throws <see cref="InvalidDataException"/> if the length or the
/// checksum turns out wrong, so a caller that reads to the end can trust what it got.
/// </summary>
public sealed class CheckedStream : ReadOnlyStream
{
    private readonly Stream _inner;
    private readonly long _length;
    private readonly string _name;
    private readonly IncrementalHash? _hash;
    private readonly byte[] _expectedHash;
    private readonly uint _expectedCrc;
    private uint _crc;
    private long _position;
    private bool _finished;

    private CheckedStream(Stream inner, long length, string name, HashAlgorithmName? algorithm, byte[] expectedHash, uint expectedCrc)
    {
        (_inner, _length, _name, _expectedHash, _expectedCrc) = (inner, length, name, expectedHash, expectedCrc);
        _hash = algorithm is { } chosen ? IncrementalHash.CreateHash(chosen) : null;
    }

    /// <summary>Takes ownership of <paramref name="inner"/>. The name appears in the error, to say which part is damaged.</summary>
    public static CheckedStream WithHash(Stream inner, long length, string name, HashAlgorithmName algorithm, byte[] expected) =>
        new(inner, length, name, algorithm, expected, 0);

    /// <inheritdoc cref="WithHash"/>
    public static CheckedStream WithCrc32(Stream inner, long length, string name, uint expected) =>
        new(inner, length, name, null, [], expected);

    public override long Length => _length;

    public override long Position
    {
        get => _position;
        set => throw new NotSupportedException();
    }

    public override int Read(Span<byte> buffer)
    {
        if (buffer.Length == 0)
        {
            return 0;
        }

        var count = _inner.Read(buffer);
        _position += count;
        if (_position > _length || (count == 0 && _position != _length))
        {
            throw new InvalidDataException($"\"{_name}\" has the wrong length.");
        }

        var data = buffer[..count];
        if (_hash is null)
        {
            _crc = Crc32.Compute(data, _crc);
        }
        else if (!_finished)
        {
            _hash.AppendData(data);
        }

        // Checking as soon as the last byte arrives means nobody has to remember to read once more at the end.
        if (_position == _length && !_finished)
        {
            _finished = true;
            if (_hash is null ? _crc != _expectedCrc : !_hash.GetHashAndReset().AsSpan().SequenceEqual(_expectedHash))
            {
                throw new InvalidDataException($"\"{_name}\" is damaged: its checksum doesn't match.");
            }
        }

        return count;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hash?.Dispose();
            _inner.Dispose();
        }

        base.Dispose(disposing);
    }
}
