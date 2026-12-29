using MacBoot.Core;

namespace MacBoot.TestKit;

/// <summary>Bytes in memory, readable like a file.</summary>
public sealed class BytesSource(byte[] bytes) : ByteSource
{
    public override long Length => bytes.Length;

    protected override void ReadCore(long offset, Span<byte> buffer) => bytes.AsSpan((int)offset, buffer.Length).CopyTo(buffer);
}

public static class TestData
{
    /// <summary>The same bytes every time for the same seed.</summary>
    public static byte[] Bytes(int count, int seed = 1)
    {
        var bytes = new byte[count];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }
}
