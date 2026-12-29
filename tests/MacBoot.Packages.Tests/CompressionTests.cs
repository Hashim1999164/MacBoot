using System.Buffers.Binary;
using System.Security.Cryptography;
using MacBoot.Packages.Compression;
using MacBoot.TestKit;

namespace MacBoot.Packages.Tests;

/// <summary>Compares the decoder with files made by liblzma, the reference implementation. See Data/make-xz-fixtures.py.</summary>
public class CompressionTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Data", "xz");

    public static TheoryData<string, int, string> Fixtures { get; } = new(File.ReadLines(Path.Combine(Folder, "expected.txt"))
        .Select(line => line.Split(' ')).Select(fields => (fields[0], int.Parse(fields[1]), fields[2])));

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Decodes_what_the_reference_encoder_wrote(string name, int size, string hash)
    {
        var output = new byte[size];
        new XzDecoder().Decode(Load(name), output);
        Assert.Equal(hash, Convert.ToHexStringLower(SHA256.HashData(output)));
    }

    [Fact]
    public void One_decoder_can_be_used_again()
    {
        var decoder = new XzDecoder();
        foreach (var row in Fixtures)
        {
            var (name, size, hash) = row.Data;
            var output = new byte[size];
            decoder.Decode(Load(name), output);
            Assert.Equal(hash, Convert.ToHexStringLower(SHA256.HashData(output)));
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void A_size_that_does_not_match_is_refused(int difference) =>
        Assert.Throws<InvalidDataException>(() => new XzDecoder().Decode(Load("text"), new byte[392480 + difference]));

    [Fact]
    public void Every_possible_truncation_is_refused()
    {
        var data = Load("one-byte");
        for (var length = 0; length < data.Length; length++)
        {
            Assert.Throws<InvalidDataException>(() => new XzDecoder().Decode(data.AsSpan(0, length), new byte[1]));
        }
    }

    [Theory]
    [InlineData("mixed")]
    [InlineData("three-blocks")]
    [InlineData("mixed-check-sha256")]
    public void Any_damage_is_refused_and_never_crashes(string name)
    {
        // These files carry checksums, so one flipped bit anywhere has to be noticed.
        var original = Load(name);
        var size = Fixtures.Single(row => row.Data.Item1 == name).Data.Item2;
        var random = new Random(1);
        Parallel.ForEach(Enumerable.Range(0, 250).Select(_ => (At: random.Next(original.Length), Bit: random.Next(8))).ToList(), damage =>
        {
            var data = (byte[])original.Clone();
            data[damage.At] ^= (byte)(1 << damage.Bit);
            Assert.Throws<InvalidDataException>(() => new XzDecoder().Decode(data, new byte[size]));
        });
    }

    [Fact]
    public void Damage_without_a_checksum_never_crashes()
    {
        // Apple's files have no checksum at this level, so damage may go unnoticed here. It must still end cleanly.
        var original = Load("mixed-check-none");
        var random = new Random(2);
        Parallel.ForEach(Enumerable.Range(0, 400).Select(_ => (At: random.Next(40, original.Length - 40), Value: (byte)random.Next(256))).ToList(), damage =>
        {
            var data = (byte[])original.Clone();
            data[damage.At] = damage.Value;
            try
            {
                new XzDecoder().Decode(data, new byte[450000]);
            }
            catch (InvalidDataException)
            {
                // Refused, as it should be when the damage is noticeable.
            }
        });
    }

    [Fact]
    public void Pbzx_blocks_come_out_in_order_however_they_are_read()
    {
        // Compressed and stored blocks alternate, as in Apple's archives. The last block is shorter.
        var archive = new MemoryStream();
        var expected = new MemoryStream();
        archive.Write("pbzx"u8);
        WriteNumber(archive, 450000);
        for (var i = 0; i < 40; i++)
        {
            var stored = TestData.Bytes(i == 39 ? 1234 : 200_000, i);
            foreach (var (packed, size, plain) in new[] { (Load("mixed"), 450000, Decode("mixed", 450000)), (stored, stored.Length, stored) })
            {
                WriteNumber(archive, size);
                WriteNumber(archive, packed.Length);
                archive.Write(packed);
                expected.Write(plain);
            }
        }

        foreach (var bufferSize in new[] { 777, 1 << 20 })
        {
            using var stream = new PbzxStream(new MemoryStream(archive.ToArray()));
            using var output = new MemoryStream();
            var buffer = new byte[bufferSize];
            for (int count; (count = stream.Read(buffer)) > 0;)
            {
                output.Write(buffer, 0, count);
            }

            Assert.True(output.ToArray().AsSpan().SequenceEqual(expected.ToArray()));
        }
    }

    [Fact]
    public void A_pbzx_stream_can_be_abandoned_halfway()
    {
        var archive = new MemoryStream();
        archive.Write("pbzx"u8);
        WriteNumber(archive, 450000);
        for (var i = 0; i < 20; i++)
        {
            WriteNumber(archive, 450000);
            WriteNumber(archive, Load("mixed").Length);
            archive.Write(Load("mixed"));
        }

        var source = new MemoryStream(archive.ToArray());
        using (var stream = new PbzxStream(source))
        {
            stream.ReadExactly(new byte[500_000]);
        }

        Assert.False(source.CanRead);
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(1L << 40, 100)]
    [InlineData(100, 0)]
    [InlineData(100, 101)]
    [InlineData(100, 1L << 40)]
    public void Impossible_pbzx_sizes_are_refused(long unpacked, long packed)
    {
        var archive = new MemoryStream();
        archive.Write("pbzx"u8);
        WriteNumber(archive, 1000);
        WriteNumber(archive, unpacked);
        WriteNumber(archive, packed);
        archive.Write(new byte[200]);
        archive.Position = 0;
        using var stream = new PbzxStream(archive);
        Assert.Throws<InvalidDataException>(() => stream.Read(new byte[10]));
    }

    private static byte[] Load(string name) => File.ReadAllBytes(Path.Combine(Folder, name + ".xz"));

    private static byte[] Decode(string name, int size)
    {
        var output = new byte[size];
        new XzDecoder().Decode(Load(name), output);
        return output;
    }

    private static void WriteNumber(Stream stream, long value)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        stream.Write(bytes);
    }
}
