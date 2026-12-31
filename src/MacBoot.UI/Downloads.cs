using MacBoot.Downloader;

namespace MacBoot.UI;

/// <summary>What the window needs to download an installer. In the app, all of it comes from MacBoot.Downloader.</summary>
/// <param name="List">Reads Apple's list of installers.</param>
/// <param name="Existing">How much of an installer is in a folder already.</param>
/// <param name="Get">Downloads an installer into a folder and returns the path of the file.</param>
internal sealed record Downloads(
    Func<CancellationToken, Task<IReadOnlyList<MacInstaller>>> List,
    Func<MacInstaller, string, long> Existing,
    Func<MacInstaller, string, IProgress<DownloadProgress>, CancellationToken, Task<string>> Get);
