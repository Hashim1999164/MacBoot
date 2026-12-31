using System.Diagnostics;
using MacBoot.Core;
using MacBoot.Downloader;
using MacBoot.Installer;

namespace MacBoot.Lab;

/// <summary>Prints a line for every tenth of a stage.</summary>
internal sealed class ConsoleProgress(Stopwatch watch) : IProgress<BuildProgress>, IProgress<DownloadProgress>
{
    private readonly Lock _lock = new();
    private Enum? _stage;
    private long _tenth;

    public void Report(BuildProgress value) => Report(value.Stage, value.Done, value.Total);

    public void Report(DownloadProgress value) => Report(value.Stage, value.Done, value.Total);

    private void Report(Enum stage, long done, long total)
    {
        lock (_lock)
        {
            var tenth = total == 0 ? 0 : done * 10 / total;
            if (!stage.Equals(_stage) || tenth > _tenth)
            {
                (_stage, _tenth) = (stage, tenth);
                Console.WriteLine($"    {stage}: {ByteSize.Format(done)} of {ByteSize.Format(total)}; {watch.Elapsed.TotalSeconds:F1} s");
            }
        }
    }
}
