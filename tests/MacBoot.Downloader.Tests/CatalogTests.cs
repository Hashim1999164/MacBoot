using MacBoot.Core;
using MacBoot.TestKit;

namespace MacBoot.Downloader.Tests;

public class CatalogTests
{
    private readonly FakeApple _apple = new();

    [Fact]
    public async Task The_list_has_every_complete_installer_with_the_newest_first()
    {
        _apple.Add("macOS Monterey", "12.7.6", "21H1320", FakeApple.Bytes(10))
            .Add("macOS 27 Golden Gate", "27.2.1", "26B7131", FakeApple.Bytes(20), intel: 0, silicon: 2)
            .Add("macOS 27 Golden Gate", "27.2.1", "26B131", FakeApple.Bytes(30), intel: 0, silicon: 9)
            .Add("macOS Sequoia", "15.10", "24K1a", FakeApple.Bytes(40))
            .Add("macOS Sequoia", "15.8.5", "24H350", FakeApple.Bytes(50));
        var list = await ReadAsync();
        Assert.Equal(["macOS Golden Gate 27.2.1 (26B131).pkg", "macOS Golden Gate 27.2.1 (26B7131).pkg", "macOS Sequoia 15.10 (24K1a).pkg", "macOS Sequoia 15.8.5 (24H350).pkg", "macOS Monterey 12.7.6 (21H1320).pkg"],
            list.Select(installer => installer.FileName));
        Assert.Equal([false, true, false, false, false], list.Select(installer => installer.IsForFewMacs));
        Assert.Equal([false, false, true, true, true], list.Select(installer => installer.IsForIntel));
        Assert.Equal((27, 30L, new DateTime(2026, 12, 3, 18, 0, 0, DateTimeKind.Utc)), (list[0].Release, list[0].Size, list[0].Published));
    }

    [Theory]
    [InlineData(28, 1)]
    [InlineData(27, 2)]
    [InlineData(26, 3)]
    public async Task The_list_of_the_newest_macOS_is_used(int newest, int requests)
    {
        _apple.Add("macOS Future", "28.0", "27A1", FakeApple.Bytes(10)).Newest = newest;
        Assert.Single(await ReadAsync());
        Assert.Equal(requests, _apple.Requests.Count(request => request.Path.EndsWith(".sucatalog.gz", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("macOS ..\\..\\evil", "27.0", "26A1")]
    [InlineData("macOS Test", "27/../../0", "26A1")]
    [InlineData("macOS Test", "27.0", "26A1:x")]
    [InlineData("macOS Test", "27.0\n", "")]
    [InlineData("Xcode", "27.0", "26A1")]
    public async Task What_cannot_be_the_name_of_a_file_is_left_out(string title, string version, string build)
    {
        _apple.Add(title, version, build, FakeApple.Bytes(10)).Add("macOS Good", "14.8", "23J1", FakeApple.Bytes(10));
        Assert.Equal("macOS Good 14.8", Assert.Single(await ReadAsync()).Name);
    }

    [Fact]
    public async Task Other_servers_and_other_packages_are_left_out_without_asking_them()
    {
        _apple.Add("macOS Test", "27.0", "26A1", FakeApple.Bytes(10), host: "swcdn.apple.com.example.org")
            .Add("macOS Old", "10.15.7", "19H15", FakeApple.Bytes(10), name: "InstallESDDmg.pkg")
            .Add("macOS Good", "14.8", "23J1", FakeApple.Bytes(10));
        Assert.Equal("macOS Good 14.8", Assert.Single(await ReadAsync()).Name);
        Assert.Equal(1, _apple.Requests.Count(request => request.Path.EndsWith(".dist", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>Sign in to this network</html>")]
    [InlineData("<plist version=\"1.0\"><dict/></plist>")]
    [InlineData("<plist version=\"1.0\"><dict><key>Products</key><array/></dict></plist>")]
    public async Task An_answer_that_is_not_a_list_has_its_own_message(string text)
    {
        _apple.Files["list"] = FakeApple.Pack(text);
        Assert.Equal(Problems.AppleAnswerUnknown, (await Assert.ThrowsAsync<MacBootException>(ReadAsync)).Problem);
        _apple.Files["list"] = System.Text.Encoding.UTF8.GetBytes(text);
        Assert.Equal(Problems.AppleAnswerUnknown, (await Assert.ThrowsAsync<MacBootException>(ReadAsync)).Problem);
    }

    [Fact]
    public async Task Whoever_waits_for_the_list_soon_hears_that_there_is_no_connection()
    {
        _apple.Before = (_, _) => throw new HttpRequestException("offline");
        using var server = new AppleServer(_apple, [.. Enumerable.Repeat(TimeSpan.Zero, 6)]);
        var error = await Assert.ThrowsAsync<MacBootException>(() => AppleCatalog.ReadAsync(server, CancellationToken.None));
        Assert.Equal(Problems.AppleUnreachable, error.Problem);
        Assert.Equal(4, _apple.Requests.Count);
    }

    [Theory]
    [InlineData("https://swcdn.apple.com/a", true)]
    [InlineData("http://swcdn.apple.com/a", false)]
    [InlineData("https://apple.com.example.org/a", false)]
    [InlineData("https://evilapple.com/a", false)]
    [InlineData("https://swcdn.apple.com:8443/a", false)]
    [InlineData("https://swcdn.apple.com@example.org/a", false)]
    [InlineData("https://somebody@swcdn.apple.com/a", false)]
    [InlineData("file://swcdn.apple.com/a", false)]
    public async Task Only_Apples_servers_are_ever_asked(string address, bool isApples)
    {
        Assert.Equal(isApples, AppleServer.IsApples(new Uri(address)));
        using var server = new AppleServer(_apple, []);
        if (!isApples)
        {
            await Assert.ThrowsAsync<MacBootException>(() => server.ReadAsync(new Uri(address), 100, CancellationToken.None));
            Assert.Empty(_apple.Requests);
        }
    }

    private async Task<IReadOnlyList<MacInstaller>> ReadAsync()
    {
        using var server = new AppleServer(_apple, []);
        return await AppleCatalog.ReadAsync(server, CancellationToken.None);
    }
}
