using System.Globalization;
using MacBoot.Filesystems.HfsPlus;

namespace MacBoot.Filesystems.Tests;

/// <summary>Compares MacBoot's name rules with what macOS itself stored on an HFS+ volume.</summary>
public class HfsPlusNamesTests
{
    private static readonly ILookup<string, string[]> Measured = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Data", "hfs-name-order.txt"))
        .Where(line => !line.StartsWith('#')).Select(line => line.Split(' ')).ToLookup(fields => fields[0], fields => fields[1..]);

    [Fact]
    public void Names_sort_in_the_order_macOS_stored_them()
    {
        var names = Measured["order"].Select(Text).ToList();
        Assert.Equal(1092, names.Count);
        for (var i = 1; i < names.Count; i++)
        {
            Assert.True(HfsPlusNames.Compare(names[i - 1], names[i]) < 0, $"line {i}: {Hex(names[i - 1])} should come before {Hex(names[i])}");
            Assert.True(HfsPlusNames.Compare(names[i], names[i - 1]) > 0);
        }
    }

    [Fact]
    public void Names_macOS_treats_as_the_same_compare_equal()
    {
        Assert.NotEmpty(Measured["same"]);
        Assert.All(Measured["same"], pair => Assert.Equal(0, HfsPlusNames.Compare(Text([pair[0]]), Text([pair[1]]))));
    }

    [Fact]
    public void Characters_macOS_skips_make_no_difference()
    {
        Assert.NotEmpty(Measured["ignored"]);
        Assert.All(Measured["ignored"], fields => Assert.Equal(0, HfsPlusNames.Compare($"a{Text(fields)}b", "ab")));
    }

    [Fact]
    public void Names_are_stored_in_the_form_macOS_stores_them()
    {
        Assert.NotEmpty(Measured["decomposed"]);
        Assert.All(Measured["decomposed"], fields => Assert.Equal(Hex(Text(fields[1..])), Hex(HfsPlusNames.ToStored(Text(fields[..1])))));
    }

    [Fact]
    public void Slash_and_colon_trade_places()
    {
        Assert.Equal("a/b", HfsPlusNames.ToStored("a:b"));
        Assert.Equal("a:b", HfsPlusNames.FromStored("a/b"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\0b")]
    public void Unsafe_names_are_refused(string name) => Assert.Throws<InvalidDataException>(() => HfsPlusNames.ToStored(name));

    [Fact]
    public void Names_can_have_255_characters_but_not_more()
    {
        Assert.Equal(255, HfsPlusNames.ToStored(new string('x', 255)).Length);
        Assert.Throws<InvalidDataException>(() => HfsPlusNames.ToStored(new string('x', 256)));
    }

    private static string Text(string[] units) => string.Concat(units.Select(unit => (char)ushort.Parse(unit, NumberStyles.HexNumber, CultureInfo.InvariantCulture)));

    private static string Hex(string text) => string.Join(' ', text.Select(c => ((int)c).ToString("x4", CultureInfo.InvariantCulture)));
}
