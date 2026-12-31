using MacBoot.Downloader;

namespace MacBoot.Lab;

/// <summary>The part that MacBoot.VirtualStick, which shares the other file, has no use for.</summary>
internal sealed partial class ConsoleProgress : IProgress<DownloadProgress>
{
    public void Report(DownloadProgress value) => Report(value.Stage, value.Done, value.Total);
}
