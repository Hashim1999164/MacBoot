using System.Buffers.Binary;
using System.Collections.Concurrent;
using MacBoot.Core;

namespace MacBoot.Filesystems.HfsPlus;

/// <summary>Reads one HFS+ B-tree. Every offset taken from the disk is checked before use.</summary>
internal sealed class HfsPlusBTree
{
    private const sbyte LeafNode = -1;
    private const sbyte IndexNode = 0;
    private const int CacheSize = 16 << 20;
    private readonly ByteSource _file;
    private readonly ConcurrentDictionary<uint, Node> _cache = new();
    private readonly int _nodeSize;
    private readonly uint _root;
    private readonly uint _firstLeaf;
    private readonly uint _nodeCount;

    public HfsPlusBTree(ByteSource file)
    {
        _file = file;
        if (file.Length < 512)
        {
            throw new InvalidDataException("A volume index is missing.");
        }

        var header = file.ReadBytes(14, 106);
        _root = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(2));
        _firstLeaf = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(10));
        _nodeSize = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(18));
        _nodeCount = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(22));
        if (_nodeSize is < 512 or > 32768 || !int.IsPow2(_nodeSize) || (long)_nodeCount * _nodeSize > file.Length)
        {
            throw new InvalidDataException("A volume index has impossible dimensions.");
        }
    }

    /// <summary>Tells how a record's key sorts against the wanted key: negative before, zero equal, positive after.</summary>
    internal delegate int KeyOrder(ReadOnlySpan<byte> key);

    /// <summary>Tells how two keys sort against each other.</summary>
    internal delegate int KeyComparison(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right);

    /// <summary>
    /// Finds the last leaf record that doesn't sort after the wanted key, walking down from the root like macOS does.
    /// Returns null when every record sorts after it.
    /// </summary>
    public Position? Seek(KeyOrder order)
    {
        if (_root == 0)
        {
            return null;
        }

        var number = _root;
        for (var depth = 0; depth < 16; depth++)
        {
            var node = ReadNode(number);
            int low = 0, high = node.Count - 1;
            while (low <= high)
            {
                var middle = (low + high) / 2;
                if (order(node.Key(middle)) <= 0)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle - 1;
                }
            }

            if (high < 0)
            {
                return null;
            }

            if (node.Kind == LeafNode)
            {
                return new Position(this, node, high);
            }

            if (node.Kind != IndexNode || node.Data(high).Length < 4)
            {
                break;
            }

            number = BinaryPrimitives.ReadUInt32BigEndian(node.Data(high));
        }

        throw new InvalidDataException("A volume index is damaged.");
    }

    /// <summary>Every leaf record, in order, starting at the first leaf.</summary>
    public Position? First()
    {
        if (_firstLeaf == 0)
        {
            return null;
        }

        var node = ReadNode(_firstLeaf);
        return node.Count > 0 ? new Position(this, node, 0) : null;
    }

    /// <summary>
    /// Reads every node and checks that the index is complete, in order and linked correctly, like fsck_hfs does.
    /// Looking files up only finds the damage that happens to be in the way.
    /// </summary>
    /// <param name="compare">Null for an index that should have no records.</param>
    public void Check(KeyComparison? compare)
    {
        // The first node has three records at fixed places: the header, 128 spare bytes, and a map of the nodes in use.
        const int MapOffset = 248;
        var header = _file.ReadBytes(0, _nodeSize);
        var depth = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(14));
        var records = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(20));
        var lastLeaf = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(28));
        Expect(header.AsSpan(0, 14).SequenceEqual((ReadOnlySpan<byte>)[0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 3, 0, 0]));
        Expect(new Node(0, header) is { } first && (first.Offset(0), first.Offset(1), first.Offset(2), first.Offset(3)) == (14, 120, MapOffset, _nodeSize - 8));
        Expect((long)_nodeCount * _nodeSize == _file.Length && depth <= 16 && depth == 0 == (_root == 0));
        Expect(compare is not null || (records | _root | _firstLeaf | lastLeaf) == 0);

        // Level by level from the root. Each index record holds a node's number and repeats that node's first key.
        var used = new HashSet<uint> { 0 };
        List<(uint Number, byte[]? FirstKey)> level = _root == 0 ? [] : [(_root, null)];
        for (int height = depth; height > 0; height--)
        {
            var below = new List<(uint, byte[]?)>();
            byte[]? previous = null;
            uint count = 0;
            for (var i = 0; i < level.Count; i++)
            {
                var node = ReadNode(level[i].Number);
                Expect(used.Add(node.Number) && node.Count > 0 && node.Height == height && node.Kind == (height == 1 ? LeafNode : IndexNode));
                Expect(node.Backward == (i == 0 ? 0 : level[i - 1].Number) && node.Forward == (i == level.Count - 1 ? 0 : level[i + 1].Number));
                Expect(level[i].FirstKey is not { } expected || node.Key(0).SequenceEqual(expected));
                for (var record = 0; record < node.Count; record++, count++)
                {
                    var key = node.Key(record).ToArray();
                    Expect(previous is null || compare!(previous, key) < 0);
                    previous = key;
                    if (height > 1)
                    {
                        Expect(node.Data(record).Length == 4);
                        below.Add((BinaryPrimitives.ReadUInt32BigEndian(node.Data(record)), key));
                    }
                }
            }

            Expect(height > 1 || (count == records && level[0].Number == _firstLeaf && level[^1].Number == lastLeaf));
            level = below;
        }

        // Nodes that aren't in use have to be counted as free, and be empty.
        Expect(_nodeCount <= (_nodeSize - MapOffset - 8) * 8 && BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(40)) == _nodeCount - used.Count);
        for (uint number = 0; number < (_nodeSize - MapOffset - 8) * 8; number++)
        {
            var isUsed = used.Contains(number);
            Expect((header[MapOffset + number / 8] & (0x80 >> (int)(number % 8))) != 0 == isUsed);
            Expect(isUsed || number >= _nodeCount || !_file.ReadBytes((long)number * _nodeSize, _nodeSize).AsSpan().ContainsAnyExcept((byte)0));
        }

        static void Expect(bool condition)
        {
            if (!condition)
            {
                throw new InvalidDataException("A volume index is damaged.");
            }
        }
    }

    private Node ReadNode(uint number)
    {
        if (number == 0 || number >= _nodeCount)
        {
            throw new InvalidDataException("A volume index points outside itself.");
        }

        // The same few nodes are needed for every file, and a USB drive is slow at reading small pieces.
        if (_cache.TryGetValue(number, out var node))
        {
            return node;
        }

        node = new Node(number, _file.ReadBytes((long)number * _nodeSize, _nodeSize));
        if (_cache.Count < CacheSize / _nodeSize)
        {
            _cache.TryAdd(number, node);
        }

        return node;
    }

    internal readonly struct Position(HfsPlusBTree tree, Node node, int index)
    {
        public ReadOnlySpan<byte> Key => node.Key(index);

        public ReadOnlySpan<byte> Data => node.Data(index);

        public Position? Next()
        {
            if (index + 1 < node.Count)
            {
                return new Position(tree, node, index + 1);
            }

            if (node.Forward == 0)
            {
                return null;
            }

            // Leaves are linked both ways. Checking the link back means a damaged chain can't send us round in circles.
            var next = tree.ReadNode(node.Forward);
            if (next.Kind != LeafNode || next.Backward != node.Number || next.Count == 0)
            {
                throw new InvalidDataException("A volume index has a broken chain.");
            }

            return new Position(tree, next, 0);
        }
    }

    internal sealed class Node
    {
        private readonly byte[] _bytes;

        public Node(uint number, byte[] bytes)
        {
            (Number, _bytes) = (number, bytes);
            Count = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(10));
            if (14 + 2 * (Count + 1) > bytes.Length)
            {
                throw new InvalidDataException("A volume index node claims too many records.");
            }

            var previous = 14;
            for (var i = 0; i <= Count; i++)
            {
                var offset = Offset(i);
                if (offset < previous || offset > bytes.Length - 2 * (Count + 1))
                {
                    throw new InvalidDataException("A volume index node has overlapping records.");
                }

                previous = offset;
            }
        }

        public uint Number { get; }

        public int Count { get; }

        public uint Forward => BinaryPrimitives.ReadUInt32BigEndian(_bytes);

        public uint Backward => BinaryPrimitives.ReadUInt32BigEndian(_bytes.AsSpan(4));

        public sbyte Kind => (sbyte)_bytes[8];

        public byte Height => _bytes[9];

        public ReadOnlySpan<byte> Key(int index)
        {
            var record = Record(index);
            var length = record.Length >= 2 ? BinaryPrimitives.ReadUInt16BigEndian(record) : int.MaxValue;
            return length <= record.Length - 2
                ? record.Slice(2, length)
                : throw new InvalidDataException("A volume index record is cut short.");
        }

        public ReadOnlySpan<byte> Data(int index)
        {
            var start = 2 + Key(index).Length;
            start += start & 1;
            var record = Record(index);
            return start <= record.Length ? record[start..] : [];
        }

        /// <summary>Record positions are listed backwards from the end of the node; the last one marks the free space.</summary>
        public int Offset(int index) => BinaryPrimitives.ReadUInt16BigEndian(_bytes.AsSpan(_bytes.Length - 2 * (index + 1)));

        private ReadOnlySpan<byte> Record(int index) => _bytes.AsSpan(Offset(index)..Offset(index + 1));
    }
}
