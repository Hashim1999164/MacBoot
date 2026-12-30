using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using MacBoot.Core;

namespace MacBoot.UI.Tests;

/// <summary>What MacBoot writes down. People pass their log on when they need help, so nothing private may be in it.</summary>
public sealed class LogTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("MacBoot").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>What .NET says on Windows about each error, and what may stay of it.</summary>
    [Theory]
    [InlineData(
        "System.IO.IOException: The process cannot access the file 'C:\\Users\\Sam\\a.pkg' because it is being used by another process.\r\n   at Microsoft.Win32.SafeHandles.SafeFileHandle.CreateFile(String fullPath, FileMode mode)\r\n   at MacBoot.Core.FileByteSource..ctor(String path)",
        "System.IO.IOException\n   at Microsoft.Win32.SafeHandles.SafeFileHandle.CreateFile(String fullPath, FileMode mode)\n   at MacBoot.Core.FileByteSource..ctor(String path)")]
    [InlineData(
        "System.IO.FileNotFoundException: Could not find file 'C:\\Users\\Sam\\a.pkg'.\r\nFile name: 'C:\\Users\\Sam\\a.pkg'\r\n   at System.IO.FileStream..ctor(String path)",
        "System.IO.FileNotFoundException\n   at System.IO.FileStream..ctor(String path)")]
    [InlineData(
        "System.ComponentModel.Win32Exception (0x800701B1, 433): USBSTOR\\DISK&VEN_SANDISK\\4C53000123 is gone.\r\n   at MacBoot.Storage.Win32DiskApi.Check(BOOL success)",
        "System.ComponentModel.Win32Exception (0x800701B1, 433)\n   at MacBoot.Storage.Win32DiskApi.Check(BOOL success)")]
    [InlineData(
        "System.InvalidOperationException: Outside 4C53000123\r\n ---> System.ComponentModel.Win32Exception (5): Access is denied: C:\\Users\\Sam\r\n   at A.B()\r\n   --- End of inner exception stack trace ---\r\n   at C.D()",
        "System.InvalidOperationException\n ---> System.ComponentModel.Win32Exception (5)\n   at A.B()\n   --- End of inner exception stack trace ---\n   at C.D()")]
    [InlineData("System.AggregateException: One or more errors occurred. (C:\\Users\\Sam)\n ---> (Inner Exception #0) System.TimeoutException: C:\\Users\\Sam", "System.AggregateException")]
    [InlineData("C:\\Users\\Sam\\NoSuchException is only the name of a folder", "")]
    public void Errors_are_noted_without_their_messages(string error, string note) => Assert.Equal(note, ErrorNotes.Describe(error));

    [Fact]
    public void An_error_leaves_its_kind_its_number_and_its_place_in_the_log()
    {
        const string Private = @"C:\Users\Sam\4C53000123";
        var lines = new List<string>();
        void Listen(string line)
        {
            lock (lines)
            {
                lines.Add(line);
            }
        }

        Log.Written += Listen;
        try
        {
            ErrorNotes.Log(new MacBootException(Problems.DriveGone, Thrown(new Win32Exception(433, Private))));
            ErrorNotes.Log(new MacBootException(Problems.OldInstaller));
            ErrorNotes.Log(Thrown(new FormatException(Private)));
        }
        finally
        {
            Log.Written -= Listen;
        }

        // Other tests may have written something at the same time.
        var drive = Assert.Single(lines, line => line.StartsWith("Problem \"drive-gone\"", StringComparison.Ordinal) && line.Contains(nameof(Thrown), StringComparison.Ordinal));
        Assert.Contains("System.ComponentModel.Win32Exception (433)\n", drive, StringComparison.Ordinal);
        Assert.Contains("Problem \"old-installer\"", lines);
        var unexpected = Assert.Single(lines, line => line.StartsWith("Unexpected error\nSystem.FormatException\n", StringComparison.Ordinal));
        Assert.Contains(nameof(Thrown), unexpected, StringComparison.Ordinal);
        Assert.All(new[] { drive, unexpected }, line => Assert.DoesNotContain("Sam", line, StringComparison.Ordinal));
        Assert.All(new[] { drive, unexpected }, line => Assert.DoesNotContain("4C53", line, StringComparison.Ordinal));
    }

    [Fact]
    public void The_screen_shows_a_code_with_the_number_Windows_gave()
    {
        Assert.Equal("drive-gone, Windows error 433", ErrorNotes.Code(new MacBootException(Problems.DriveGone, new Win32Exception(433))));
        Assert.Equal("drive-gone, Windows error 5", ErrorNotes.Code(new MacBootException(Problems.DriveGone, new IOException("Reading failed.", new Win32Exception(5)))));
        Assert.Equal("drive-gone", ErrorNotes.Code(new MacBootException(Problems.DriveGone)));
        Assert.Equal("unexpected", ErrorNotes.Code(new MacBootException(Problems.Unexpected, new FormatException("Win32Exception"))));
    }

    [Fact]
    public void The_log_holds_every_line_with_its_time_and_can_be_read_meanwhile()
    {
        var line = $"This is a test {Guid.NewGuid()}";
        using var log = LogFile.Start(_folder);
        Assert.NotNull(log);
        Log.Write(line);
        var text = Read(log.File);
        Assert.Matches($@"(?m)^\d\d:\d\d:\d\d\.\d\d\d  {line}\r?$", text);

        // The first line says which MacBoot and which Windows it was.
        Assert.Matches($@"^[\d:.]+  MacBoot \d+\.\d+\.\d+, .+, {RuntimeInformation.ProcessArchitecture}, \.NET \d+", text);

        // Once it's closed, nothing more comes and nothing goes wrong.
        log.Dispose();
        Log.Write(line);
        Assert.Single(Regex.Matches(Read(log.File), line));
    }

    [Fact]
    public void Ten_logs_are_kept_and_nothing_else_is_deleted()
    {
        for (var day = 1; day <= 12; day++)
        {
            File.WriteAllText(Path.Combine(_folder, string.Create(CultureInfo.InvariantCulture, $"MacBoot-2026-01-{day:00}-120000-000.txt")), "old");
        }

        File.WriteAllText(Path.Combine(_folder, "Notes.txt"), "Mine");
        using var log = LogFile.Start(_folder);
        Assert.NotNull(log);
        var left = Directory.GetFiles(_folder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(11, left.Count);
        Assert.Equal("MacBoot-2026-01-04-120000-000.txt", left[0]);
        Assert.Contains(log.File.Name, left);
        Assert.Contains("Notes.txt", left);
    }

    [Fact]
    public void Without_a_place_for_the_log_there_is_none()
    {
        var file = Path.Combine(_folder, "file");
        File.WriteAllText(file, "A folder can't be made here.");
        Assert.Null(LogFile.Start(Path.Combine(file, "logs")));
    }

    /// <summary>The error as it is after somebody threw it, with the place where that was.</summary>
    private static Exception Thrown(Exception error)
    {
        try
        {
            throw error;
        }
        catch (Exception thrown) when (thrown == error)
        {
            return thrown;
        }
    }

    private static string Read(FileInfo file)
    {
        using var reader = new StreamReader(new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        return reader.ReadToEnd();
    }
}
