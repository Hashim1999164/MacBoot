using System.Diagnostics;
using MacBoot.Core;
using MacBoot.Installer;

namespace MacBoot.Lab;

/// <summary>Prints a line for every tenth of a stage.</summary>
internal sealed class ConsoleProgress(Stopwatch watch) : IProgress<BuildProgress>
{
    private readonly Lock _lock = new();
    private BuildStage? _stage;
    private long _tenth;

    public void Report(BuildProgress value)
    {
        lock (_lock)
        {
            var tenth = value.Total == 0 ? 0 : value.Done * 10 / value.Total;
            if (value.Stage != _stage || tenth > _tenth)
            {
                (_stage, _tenth) = (value.Stage, tenth);
                Console.WriteLine($"    {value.Stage}: {ByteSize.Format(value.Done)} of {ByteSize.Format(value.Total)}; {watch.Elapsed.TotalSeconds:F1} s");
            }
        }
    }
}
