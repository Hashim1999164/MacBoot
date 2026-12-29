using System.Buffers.Binary;

namespace MacBoot.Filesystems.HfsPlus;

/// <summary>
/// Builds a complete B-tree from records that are already sorted: leaves are filled from left to right, then each
/// index level is built from the one below. Node layout from TN1150, "B-Trees".
/// </summary>
internal sealed class HfsPlusBTreeBuilder(int nodeSize, ushort maxKeyLength, uint attributes)
{
    public const uint BigKeys = 2;
    public const uint VariableIndexKeys = 4;
    private const int DescriptorSize = 14;
    private const int MapOffset = 248;
    private const sbyte LeafKind = -1;
    private const sbyte IndexKind = 0;
    private const byte HeaderKind = 1;
    private readonly List<byte[]> _nodes = [new byte[nodeSize]];

    /// <summary>A record's key starts with its own 16-bit length, as it does on disk.</summary>
    internal readonly record struct Record(byte[] Key, byte[] Data);

    /// <param name="records">Sorted the way the tree's keys compare.</param>
    /// <param name="minimumNodes">Extra empty nodes give macOS room to add files later.</param>
    public byte[] Build(IReadOnlyList<Record> records, int minimumNodes)
    {
        var depth = 0;
        uint root = 0, firstLeaf = 0, lastLeaf = 0;
        if (records.Count > 0)
        {
            var level = AddLevel(records, LeafKind, ++depth);
            (firstLeaf, lastLeaf) = (1, (uint)_nodes.Count - 1);
            while (level.Count > 1)
            {
                level = AddLevel(level, IndexKind, ++depth);
            }

            root = (uint)_nodes.Count - 1;
        }

        var used = _nodes.Count;
        var total = Math.Max(used + used / 8, minimumNodes);
        if (total > (nodeSize - MapOffset - 8) * 8)
        {
            throw new InvalidOperationException("Too many files for one volume index.");
        }

        WriteHeader(total, depth, root, records.Count, firstLeaf, lastLeaf);
        var file = new byte[(long)total * nodeSize];
        for (var i = 0; i < used; i++)
        {
            _nodes[i].CopyTo(file, (long)i * nodeSize);
        }

        return file;
    }

    /// <summary>Adds one level of nodes and returns the index records that point at them.</summary>
    private List<Record> AddLevel(IReadOnlyList<Record> records, sbyte kind, int height)
    {
        var pointers = new List<Record>();
        byte[]? node = null;
        int position = 0, count = 0;
        foreach (var record in records)
        {
            var size = record.Key.Length + record.Data.Length;
            size += size & 1;
            if (node is null || position + size + 2 * (count + 2) > nodeSize)
            {
                var previous = node;
                node = new byte[nodeSize];
                _nodes.Add(node);
                var number = (uint)_nodes.Count - 1;
                if (previous is not null)
                {
                    BinaryPrimitives.WriteUInt32BigEndian(previous, number);
                    BinaryPrimitives.WriteUInt32BigEndian(node.AsSpan(4), number - 1);
                }

                node[8] = (byte)kind;
                node[9] = (byte)height;
                (position, count) = (DescriptorSize, 0);
                var pointer = new byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(pointer, number);
                pointers.Add(new Record(record.Key, pointer));
            }

            record.Key.CopyTo(node.AsSpan(position));
            record.Data.CopyTo(node.AsSpan(position + record.Key.Length));
            SetOffset(node, count++, position);
            position += size;
            SetOffset(node, count, position);
            BinaryPrimitives.WriteUInt16BigEndian(node.AsSpan(10), (ushort)count);
        }

        return pointers;
    }

    private void WriteHeader(int total, int depth, uint root, int records, uint firstLeaf, uint lastLeaf)
    {
        var node = _nodes[0];
        node[8] = HeaderKind;
        BinaryPrimitives.WriteUInt16BigEndian(node.AsSpan(10), 3);
        var header = node.AsSpan(DescriptorSize);
        BinaryPrimitives.WriteUInt16BigEndian(header, (ushort)depth);
        BinaryPrimitives.WriteUInt32BigEndian(header[2..], root);
        BinaryPrimitives.WriteUInt32BigEndian(header[6..], (uint)records);
        BinaryPrimitives.WriteUInt32BigEndian(header[10..], firstLeaf);
        BinaryPrimitives.WriteUInt32BigEndian(header[14..], lastLeaf);
        BinaryPrimitives.WriteUInt16BigEndian(header[18..], (ushort)nodeSize);
        BinaryPrimitives.WriteUInt16BigEndian(header[20..], maxKeyLength);
        BinaryPrimitives.WriteUInt32BigEndian(header[22..], (uint)total);
        BinaryPrimitives.WriteUInt32BigEndian(header[26..], (uint)(total - _nodes.Count));
        BinaryPrimitives.WriteUInt32BigEndian(header[32..], (uint)(total * nodeSize));
        BinaryPrimitives.WriteUInt32BigEndian(header[38..], attributes);
        for (var i = 0; i < _nodes.Count; i++)
        {
            node[MapOffset + i / 8] |= (byte)(0x80 >> (i % 8));
        }

        SetOffset(node, 0, DescriptorSize);
        SetOffset(node, 1, 120);
        SetOffset(node, 2, MapOffset);
        SetOffset(node, 3, nodeSize - 8);
    }

    /// <summary>Record positions are listed backwards from the end of the node; the last one marks the free space.</summary>
    private void SetOffset(byte[] node, int index, int offset) =>
        BinaryPrimitives.WriteUInt16BigEndian(node.AsSpan(nodeSize - 2 * (index + 1)), (ushort)offset);
}
