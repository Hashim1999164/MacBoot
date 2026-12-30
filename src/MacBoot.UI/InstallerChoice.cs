using MacBoot.Core;
using MacBoot.Installer;
using MacBoot.Packages;

namespace MacBoot.UI;

/// <summary>A macOS installer in the words the user sees.</summary>
/// <param name="Name">For example "macOS Golden Gate 27.3.1".</param>
/// <param name="RequiredSize">How many bytes the USB drive has to hold.</param>
/// <param name="IsForIntel">Whether Intel Macs can use the drive too. Every installer is for Macs with Apple silicon.</param>
/// <param name="IsKnown">False if this macOS is newer than MacBoot and packed in a way that MacBoot hasn't seen yet.</param>
internal sealed record InstallerChoice(string Path, string Name, string Build, long Size, long RequiredSize, bool IsForIntel, bool IsKnown)
{
    public string Details => $"Build {Build} · {ByteSize.Format(Size)} · Needs a USB drive that holds {ByteSize.Format(RequiredSize)}";

    public string Macs => IsForIntel ? "For Intel Macs and Macs with Apple silicon" : "For Macs with Apple silicon, not for Intel Macs";

    public string Caution => IsKnown
        ? "Experimental: no drive with this version of macOS has been tested on a real Mac yet."
        : "Experimental: this macOS is newer than MacBoot. Look for a newer version of MacBoot first.";

    /// <summary>How to start a Mac from the finished drive, for each kind of Mac that it's for. From https://support.apple.com/101578.</summary>
    public IReadOnlyList<string> Steps =>
    [
        .. IsForIntel ? ["On an Intel Mac, plug it in, turn the Mac on and hold the Option (Alt) key."] : Array.Empty<string>(),
        "On a Mac with Apple silicon, turn the Mac off and plug the drive in. Then press and hold the power button until the startup options appear.",
    ];

    /// <summary>Looks at the file and finds out which version of macOS it installs. Fails when MacBoot can't use it.</summary>
    public static InstallerChoice Read(string path, Func<string, MacInstallerPackage> open)
    {
        using var package = open(path);
        var builder = new InstallerBuilder(package);
        return new InstallerChoice(path, NameOf(package), package.Build, package.File.Length, builder.RequiredSize, builder.HasIntelStartup, package.Version is not null);
    }

    /// <summary>Since macOS 27, the app's name holds the number too. "macOS 27 Golden Gate 27.3.1" would say it twice.</summary>
    private static string NameOf(MacInstallerPackage package) =>
        package.Version is { } version ? string.Join(' ', package.Name.Split(' ').Where(word => word != version.Split('.')[0]).Append(version)) : package.Name;
}
