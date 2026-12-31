using MacBoot.Core;

namespace MacBoot.Downloader;

/// <summary>A complete installer for macOS that Apple offers.</summary>
/// <param name="Title">Apple's name for it, for example "macOS 27 Golden Gate".</param>
/// <param name="Package">The address of its InstallAssistant.pkg.</param>
/// <param name="Checksums">The address of a list with a checksum for every piece of the package.</param>
/// <param name="IsForIntel">Whether Apple names any Intel Macs that can use it.</param>
/// <param name="IsForFewMacs">Apple sometimes makes a build of its own for a few new models, while all others get another build of the same version.</param>
public sealed record MacInstaller(string Title, string Version, string Build, DateTime Published, long Size, Uri Package, Uri Checksums, bool IsForIntel, bool IsForFewMacs)
{
    /// <summary>For example "macOS Golden Gate 27.3.1".</summary>
    public string Name => MacName.With(Title, Version);

    /// <summary>For example 27.</summary>
    public int Release => System.Version.Parse(Version).Major;

    /// <summary>All of Apple's files have the same name, so MacBoot gives each its own.</summary>
    public string FileName => $"{Name} ({Build}).pkg";
}
