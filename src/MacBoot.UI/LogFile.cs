using System.Globalization;
using System.Runtime.InteropServices;
using MacBoot.Core;

namespace MacBoot.UI;

/// <summary>Keeps MacBoot's notes in a text file, one for each time it starts. The file stays on this PC.</summary>
internal sealed class LogFile : IDisposable
{
    private const int Kept = 10;
    private readonly Lock _lock = new();
    private readonly StreamWriter _writer;

    private LogFile(FileInfo file)
    {
        File = file;
        _writer = new StreamWriter(new FileStream(file.FullName, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
        Log.Written += Write;
        Log.Write($"MacBoot {typeof(LogFile).Assembly.GetName().Version?.ToString(3)}, {RuntimeInformation.OSDescription}, {RuntimeInformation.ProcessArchitecture}, {RuntimeInformation.FrameworkDescription}");
    }

    public FileInfo File { get; }

    /// <summary>Starts a new file and deletes the oldest ones. Null when that's impossible, because MacBoot works without notes, too.</summary>
    public static LogFile? Start(string folder)
    {
        try
        {
            var files = Directory.CreateDirectory(folder);
            var name = DateTime.Now.ToString("yyyy-MM-dd-HHmmss-fff", CultureInfo.InvariantCulture);
            var log = new LogFile(new FileInfo(Path.Combine(folder, $"MacBoot-{name}.txt")));
            foreach (var old in files.GetFiles("MacBoot-*.txt").OrderByDescending(file => file.Name, StringComparer.Ordinal).Skip(Kept))
            {
                Delete(old);
            }

            return log;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        Log.Written -= Write;
        lock (_lock)
        {
            _writer.Dispose();
        }
    }

    private static void Delete(FileInfo old)
    {
        try
        {
            old.Delete();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Write("An old log couldn't be deleted. Another MacBoot may still be using it.");
        }
    }

    private void Write(string line)
    {
        lock (_lock)
        {
            try
            {
                _writer.WriteLine($"{DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)}  {line}");
            }
            catch (Exception error) when (error is IOException or ObjectDisposedException)
            {
                // The disk may be full. That's no reason to stop creating an installer.
            }
        }
    }
}
