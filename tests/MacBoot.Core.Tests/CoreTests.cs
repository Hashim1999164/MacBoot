using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using MacBoot.TestKit;

namespace MacBoot.Core.Tests;

public class CoreTests
{
    [Fact]
    public void Checksums_match_their_published_test_values()
    {
        // "Check" values from the CRC catalogue at reveng.sourceforge.io: CRC-32/ISO-HDLC and CRC-64/XZ.
        Assert.Equal(0xCBF43926u, Crc32.Compute("123456789"u8));
        Assert.Equal(0x995DC9BBDF1939FAul, Crc64.Compute("123456789"u8));
        Assert.Equal(Crc32.Compute("123456789"u8), Crc32.Compute("6789"u8, Crc32.Compute("12345"u8)));
    }

    [Theory]
    [InlineData(0, "0 bytes")]
    [InlineData(999, "999 bytes")]
    [InlineData(1_500, "1.5 KB")]
    [InlineData(12_413_681_835, "12.4 GB")]
    [InlineData(32_000_000_000, "32.0 GB")]
    public void Sizes_read_the_way_drive_makers_write_them(long bytes, string text) => Assert.Equal(text, ByteSize.Format(bytes));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100_000)]
    public void A_checked_stream_passes_good_data_through(int size)
    {
        var data = TestData.Bytes(size);
        using var stream = CheckedStream.WithHash(new MemoryStream(data), size, "test", HashAlgorithmName.SHA256, SHA256.HashData(data));
        var output = new MemoryStream();
        stream.CopyTo(output);
        Assert.Equal(data, output.ToArray());
    }

    [Fact]
    public void A_checked_stream_complains_on_the_last_byte_and_not_later()
    {
        var data = TestData.Bytes(1000);
        using var stream = CheckedStream.WithCrc32(new MemoryStream(data), 1000, "test", Crc32.Compute(data) ^ 1);
        stream.ReadExactly(new byte[999]);
        Assert.Throws<InvalidDataException>(() => stream.ReadByte());
    }

    [Theory]
    [InlineData(999)]
    [InlineData(1001)]
    public void A_checked_stream_notices_a_wrong_length(int size)
    {
        var data = TestData.Bytes(size);
        using var stream = CheckedStream.WithCrc32(new MemoryStream(data), 1000, "test", Crc32.Compute(data));
        Assert.Throws<InvalidDataException>(() => stream.CopyTo(Stream.Null));
    }

    [Fact]
    public void Reading_outside_a_source_is_refused_before_memory_is_reserved()
    {
        using var source = new BytesSource(new byte[100]);
        Assert.Throws<EndOfStreamException>(() => source.ReadBytes(0, int.MaxValue));
        Assert.Throws<EndOfStreamException>(() => source.ReadBytes(-1, 1));
        Assert.Throws<EndOfStreamException>(() => source.ReadBytes(long.MaxValue, 1));
        Assert.Throws<EndOfStreamException>(() => source.Slice(50, 51));
        Assert.Throws<EndOfStreamException>(() => source.Slice(50, 50).ReadBytes(50, 1));
    }

    [Fact]
    public void Writes_outside_a_region_or_between_sectors_are_refused()
    {
        var device = new MemoryDevice(1 << 20);
        var region = device.Region(4096, 8192);
        Assert.Throws<ArgumentOutOfRangeException>(() => region.Write(8192, new byte[512]));
        Assert.Throws<ArgumentOutOfRangeException>(() => region.Write(-512, new byte[512]));
        Assert.Throws<ArgumentException>(() => region.Write(1, new byte[512]));
        Assert.Throws<ArgumentException>(() => region.Write(0, new byte[511]));
        Assert.Throws<ArgumentOutOfRangeException>(() => device.Region((1 << 20) - 512, 1024));
        Assert.Empty(device.Writes);
        region.Write(512, new byte[512]);
        Assert.Equal([(4608L, 512)], device.Writes);
    }

    [Fact]
    public void A_property_list_reads_back_as_written()
    {
        var values = new Dictionary<string, string> { ["AppName"] = "Install macOS & <friends>.app", ["Kernel Flags"] = "root-dmg=file:///x" };
        var bytes = PropertyList.Write(values);
        Assert.Equal(values, PropertyList.ReadDictionary(bytes).ToDictionary(pair => pair.Key, pair => (string)pair.Value));
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\"", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<plist>")]
    [InlineData("<plist><dict><key>a</key></dict></plist>")]
    [InlineData("<plist><dict><string>a</string><key>b</key></dict></plist>")]
    [InlineData("<plist><integer>x</integer></plist>")]
    [InlineData("<plist><data>***</data></plist>")]
    [InlineData("<html/>")]
    public void Broken_property_lists_are_refused(string xml) =>
        Assert.Throws<InvalidDataException>(() => PropertyList.Read(Encoding.UTF8.GetBytes(xml)));

    [Fact]
    public void A_deeply_nested_document_is_refused_right_away()
    {
        // Loading this with XDocument alone took more than 20 seconds.
        var xml = Encoding.UTF8.GetBytes("<plist>" + string.Concat(Enumerable.Repeat("<array>", 100_000)) + string.Concat(Enumerable.Repeat("</array>", 100_000)) + "</plist>");
        var watch = Stopwatch.StartNew();
        Assert.Throws<InvalidDataException>(() => PropertyList.Read(xml));
        Assert.Throws<InvalidDataException>(() => SafeXml.Load(xml, SafeXml.Doctype.Refuse));
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 2);
    }

    [Fact]
    public void A_document_type_is_never_processed()
    {
        var xml = "<!DOCTYPE plist [<!ENTITY a \"boom\">]><plist><string>x</string></plist>"u8.ToArray();
        Assert.Throws<InvalidDataException>(() => SafeXml.Load(xml, SafeXml.Doctype.Refuse));
        Assert.Equal("x", PropertyList.Read(xml));
        Assert.Throws<InvalidDataException>(() => PropertyList.Read("<!DOCTYPE plist [<!ENTITY a \"boom\">]><plist><string>&a;</string></plist>"u8.ToArray()));
    }
}
