using MacBoot.Core;
using MacBoot.Installer;
using MacBoot.Packages;

namespace MacBoot.UI;

/// <summary>A macOS installer in the words the user sees.</summary>
/// <param name="Name">For example "macOS Monterey 12.7.4".</param>
/// <param name="RequiredSize">How many bytes the USB drive has to hold.</param>
internal sealed record InstallerChoice(string Path, string Name, string Build, long Size, long RequiredSize)
{
    public string Details => $"Build {Build} · {ByteSize.Format(Size)} · Needs a USB drive that holds {ByteSize.Format(RequiredSize)}";

    /// <summary>Looks at the file and finds out which version of macOS it installs. Fails when MacBoot can't use it.</summary>
    public static InstallerChoice Read(string path, Func<string, MacInstallerPackage> open)
    {
        using var package = open(path);
        return new InstallerChoice(path, $"{package.Name} {package.Version}", package.Build, package.File.Length, new InstallerBuilder(package).RequiredSize);
    }
}
