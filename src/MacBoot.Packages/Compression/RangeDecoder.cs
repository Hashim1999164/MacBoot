using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace MacBoot.Packages.Compression;

/// <summary>The arithmetic decoder under LZMA. Follows Igor Pavlov's public-domain LZMA specification.</summary>
internal ref struct RangeDecoder
{
    private const uint Top = 1 << 24;
    private const int ModelBits = 11;
    private const int MoveBits = 5;
    private readonly ReadOnlySpan<byte> _input;
    private uint _range;
    private uint _code;
    private int _position;

    public RangeDecoder(ReadOnlySpan<byte> input)
    {
        if (input.Length < 5 || input[0] != 0)
        {
            throw new InvalidDataException("Compressed data is damaged.");
        }

        _input = input;
        _range = uint.MaxValue;
        _code = BinaryPrimitives.ReadUInt32BigEndian(input[1..]);
        _position = 5;
    }

    /// <summary>A correct chunk uses every input byte and leaves the code at zero.</summary>
    public readonly bool IsFinished => _position == _input.Length && _code == 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int DecodeBit(ref ushort probability)
    {
        var bound = (_range >> ModelBits) * probability;
        int bit;
        if (_code < bound)
        {
            _range = bound;
            probability += (ushort)(((1 << ModelBits) - probability) >> MoveBits);
            bit = 0;
        }
        else
        {
            _range -= bound;
            _code -= bound;
            probability -= (ushort)(probability >> MoveBits);
            bit = 1;
        }

        if (_range < Top)
        {
            Normalize();
        }

        return bit;
    }

    public uint DecodeDirectBits(int count)
    {
        uint result = 0;
        for (; count > 0; count--)
        {
            _range >>= 1;
            _code -= _range;
            var mask = 0 - (_code >> 31);
            _code += _range & mask;
            result = (result << 1) + mask + 1;
            if (_range < Top)
            {
                Normalize();
            }
        }

        return result;
    }

    public int DecodeTree(Span<ushort> probabilities, int bits)
    {
        var symbol = 1;
        for (var i = 0; i < bits; i++)
        {
            symbol = (symbol << 1) | DecodeBit(ref probabilities[symbol]);
        }

        return symbol - (1 << bits);
    }

    public int DecodeReverseTree(Span<ushort> probabilities, int bits)
    {
        int node = 1, symbol = 0;
        for (var i = 0; i < bits; i++)
        {
            var bit = DecodeBit(ref probabilities[node]);
            node = (node << 1) | bit;
            symbol |= bit << i;
        }

        return symbol;
    }

    private void Normalize()
    {
        if (_position >= _input.Length)
        {
            throw new InvalidDataException("Compressed data ends too early.");
        }

        _range <<= 8;
        _code = (_code << 8) | _input[_position++];
    }
}
