using System.Buffers.Binary;

namespace MacBoot.Packages.Compression;

/// <summary>
/// LZMA2 decoder that writes straight into the final buffer, which doubles as the dictionary. Follows the LZMA
/// specification by Igor Pavlov and the LZMA2 chunk layout described in the xz documentation.
/// </summary>
internal sealed class Lzma2Decoder
{
    private const int States = 12;
    private const int LiteralSize = 0x300;
    private readonly ushort[] _isMatch = new ushort[States << 4];
    private readonly ushort[] _isRepeat = new ushort[States];
    private readonly ushort[] _isRepeat0 = new ushort[States];
    private readonly ushort[] _isRepeat1 = new ushort[States];
    private readonly ushort[] _isRepeat2 = new ushort[States];
    private readonly ushort[] _isRepeat0Long = new ushort[States << 4];
    private readonly ushort[] _slots = new ushort[4 << 6];
    private readonly ushort[] _distances = new ushort[115];
    private readonly ushort[] _align = new ushort[16];
    private readonly ushort[] _literals = new ushort[LiteralSize << 4];
    private readonly LengthDecoder _matchLength = new();
    private readonly LengthDecoder _repeatLength = new();
    private int _state;
    private uint _distance0;
    private uint _distance1;
    private uint _distance2;
    private uint _distance3;
    private int _literalContextBits;
    private int _literalPositionMask;
    private int _positionMask;

    /// <summary>Decodes one LZMA2 block. Returns how many input bytes it used.</summary>
    public int Decode(ReadOnlySpan<byte> input, Span<byte> output, uint dictionarySize)
    {
        int used = 0, position = 0, dictionaryStart = 0;
        bool needsDictionary = true, needsProperties = true, needsState = true;
        while (true)
        {
            var control = Take(input, ref used, 1)[0];
            if (control == 0)
            {
                return position == output.Length ? used : throw Damaged();
            }

            if (control == 1 || control >= 0xE0)
            {
                needsDictionary = false;
                dictionaryStart = position;
            }
            else if (needsDictionary)
            {
                throw Damaged();
            }

            if (control < 0x80)
            {
                if (control > 2)
                {
                    throw Damaged();
                }

                var plain = BinaryPrimitives.ReadUInt16BigEndian(Take(input, ref used, 2)) + 1;
                Take(input, ref used, plain).CopyTo(Reserve(output, position, plain));
                position += plain;
                continue;
            }

            var header = Take(input, ref used, 4);
            var unpacked = ((control & 0x1F) << 16) + BinaryPrimitives.ReadUInt16BigEndian(header) + 1;
            var packed = BinaryPrimitives.ReadUInt16BigEndian(header[2..]) + 1;
            if (control >= 0xC0)
            {
                SetProperties(Take(input, ref used, 1)[0]);
                needsProperties = false;
            }

            if (needsProperties || (needsState && control < 0xA0))
            {
                throw Damaged();
            }

            if (control >= 0xA0)
            {
                ResetState();
                needsState = false;
            }

            Reserve(output, position, unpacked);
            var range = new RangeDecoder(Take(input, ref used, packed));
            DecodeChunk(ref range, output, ref position, position + unpacked, dictionaryStart, dictionarySize);
            if (!range.IsFinished)
            {
                throw Damaged();
            }
        }
    }

    private void DecodeChunk(ref RangeDecoder range, Span<byte> output, ref int position, int end, int dictionaryStart, uint dictionarySize)
    {
        while (position < end)
        {
            var positionState = (position - dictionaryStart) & _positionMask;
            if (range.DecodeBit(ref _isMatch[(_state << 4) + positionState]) == 0)
            {
                DecodeLiteral(ref range, output, position++, dictionaryStart);
                continue;
            }

            int length;
            if (range.DecodeBit(ref _isRepeat[_state]) == 0)
            {
                (_distance3, _distance2, _distance1) = (_distance2, _distance1, _distance0);
                length = _matchLength.Decode(ref range, positionState);
                _state = _state < 7 ? 7 : 10;
                _distance0 = DecodeDistance(ref range, length);
            }
            else
            {
                length = DecodeRepeat(ref range, positionState);
            }

            length += 2;
            if (_distance0 >= (uint)(position - dictionaryStart) || _distance0 >= dictionarySize || length > end - position)
            {
                throw Damaged();
            }

            CopyMatch(output, position, (int)_distance0 + 1, length);
            position += length;
        }
    }

    /// <summary>A match at one of the four most recent distances. Returns its length minus two, like a normal match.</summary>
    private int DecodeRepeat(ref RangeDecoder range, int positionState)
    {
        if (range.DecodeBit(ref _isRepeat0[_state]) == 0)
        {
            if (range.DecodeBit(ref _isRepeat0Long[(_state << 4) + positionState]) == 0)
            {
                _state = _state < 7 ? 9 : 11;
                return -1; // a single repeated byte
            }
        }
        else if (range.DecodeBit(ref _isRepeat1[_state]) == 0)
        {
            (_distance1, _distance0) = (_distance0, _distance1);
        }
        else if (range.DecodeBit(ref _isRepeat2[_state]) == 0)
        {
            (_distance2, _distance1, _distance0) = (_distance1, _distance0, _distance2);
        }
        else
        {
            (_distance3, _distance2, _distance1, _distance0) = (_distance2, _distance1, _distance0, _distance3);
        }

        var length = _repeatLength.Decode(ref range, positionState);
        _state = _state < 7 ? 8 : 11;
        return length;
    }

    private void DecodeLiteral(ref RangeDecoder range, Span<byte> output, int position, int dictionaryStart)
    {
        var previous = position > dictionaryStart ? output[position - 1] : 0;
        var context = (((position - dictionaryStart) & _literalPositionMask) << _literalContextBits) + (previous >> (8 - _literalContextBits));
        var probabilities = _literals.AsSpan(LiteralSize * context, LiteralSize);
        var symbol = 1;
        if (_state >= 7)
        {
            if (_distance0 >= (uint)(position - dictionaryStart))
            {
                throw Damaged();
            }

            int match = output[position - (int)_distance0 - 1];
            var offset = 0x100;
            while (symbol < 0x100)
            {
                match <<= 1;
                var matchBit = match & offset;
                var bit = range.DecodeBit(ref probabilities[offset + matchBit + symbol]);
                symbol = (symbol << 1) | bit;
                offset &= bit != 0 ? matchBit : ~matchBit;
            }
        }
        else
        {
            while (symbol < 0x100)
            {
                symbol = (symbol << 1) | range.DecodeBit(ref probabilities[symbol]);
            }
        }

        output[position] = (byte)symbol;
        _state = _state < 4 ? 0 : _state < 10 ? _state - 3 : _state - 6;
    }

    private uint DecodeDistance(ref RangeDecoder range, int length)
    {
        var slot = range.DecodeTree(_slots.AsSpan(Math.Min(length, 3) << 6, 64), 6);
        if (slot < 4)
        {
            return (uint)slot;
        }

        var bits = (slot >> 1) - 1;
        var distance = (2u | ((uint)slot & 1)) << bits;
        return slot < 14
            ? distance + (uint)range.DecodeReverseTree(_distances.AsSpan((int)distance - slot), bits)
            : distance + (range.DecodeDirectBits(bits - 4) << 4) + (uint)range.DecodeReverseTree(_align, 4);
    }

    private static void CopyMatch(Span<byte> output, int position, int distance, int length)
    {
        if (distance >= length)
        {
            output.Slice(position - distance, length).CopyTo(output[position..]);
            return;
        }

        // The match overlaps what it produces, so it has to be copied byte by byte.
        var window = output.Slice(position - distance, distance + length);
        for (var i = distance; i < window.Length; i++)
        {
            window[i] = window[i - distance];
        }
    }

    private void SetProperties(byte properties)
    {
        if (properties >= 9 * 5 * 5)
        {
            throw Damaged();
        }

        _literalContextBits = properties % 9;
        var literalPositionBits = properties / 9 % 5;
        if (_literalContextBits + literalPositionBits > 4)
        {
            throw Damaged();
        }

        _literalPositionMask = (1 << literalPositionBits) - 1;
        _positionMask = (1 << (properties / 45)) - 1;
    }

    private void ResetState()
    {
        const ushort Half = 1 << 10;
        foreach (var table in new[] { _isMatch, _isRepeat, _isRepeat0, _isRepeat1, _isRepeat2, _isRepeat0Long, _slots, _distances, _align, _literals })
        {
            Array.Fill(table, Half);
        }

        _matchLength.Reset(Half);
        _repeatLength.Reset(Half);
        _state = 0;
        _distance0 = _distance1 = _distance2 = _distance3 = 0;
    }

    private static ReadOnlySpan<byte> Take(ReadOnlySpan<byte> input, ref int used, int count)
    {
        if (count > input.Length - used)
        {
            throw new InvalidDataException("Compressed data ends too early.");
        }

        used += count;
        return input.Slice(used - count, count);
    }

    private static Span<byte> Reserve(Span<byte> output, int position, int count) =>
        count <= output.Length - position ? output.Slice(position, count) : throw Damaged();

    private static InvalidDataException Damaged() => new("Compressed data is damaged.");

    private sealed class LengthDecoder
    {
        private readonly ushort[] _choice = new ushort[2];
        private readonly ushort[] _low = new ushort[16 << 3];
        private readonly ushort[] _middle = new ushort[16 << 3];
        private readonly ushort[] _high = new ushort[256];

        public void Reset(ushort value)
        {
            Array.Fill(_choice, value);
            Array.Fill(_low, value);
            Array.Fill(_middle, value);
            Array.Fill(_high, value);
        }

        public int Decode(ref RangeDecoder range, int positionState) =>
            range.DecodeBit(ref _choice[0]) == 0 ? range.DecodeTree(_low.AsSpan(positionState << 3, 8), 3)
            : range.DecodeBit(ref _choice[1]) == 0 ? 8 + range.DecodeTree(_middle.AsSpan(positionState << 3, 8), 3)
            : 16 + range.DecodeTree(_high, 8);
    }
}
