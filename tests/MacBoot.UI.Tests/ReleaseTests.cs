using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MacBoot.UI.Tests;

/// <summary>About the program files themselves, as people download them.</summary>
public class ReleaseTests
{
    private static readonly string Project = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));

    [Fact]
    public void Everything_in_the_program_is_in_the_notices()
    {
        // The compiler lists what the program needs, including what its packages bring along.
        using var needs = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "MacBoot.deps.json")));
        var shipped = from package in Assert.Single(needs.RootElement.GetProperty("targets").EnumerateObject()).Value.EnumerateObject()
                      where !package.Name.StartsWith("MacBoot", StringComparison.Ordinal) && IsForWindows(package.Value)
                      select package.Name;
        var notices = File.ReadAllText(Path.Combine(Project, "THIRD-PARTY-NOTICES.md"));
        var section = notices[notices.IndexOf("## Shipped with MacBoot", StringComparison.Ordinal)..notices.IndexOf("## Used while building", StringComparison.Ordinal)];
        var listed = Regex.Matches(section, @"(?m)^\| ([\w.]+) \| ([\d.]+) \| MIT \|").Select(row => $"{row.Groups[1].Value}/{row.Groups[2].Value}");
        Assert.Equal(shipped.Order(StringComparer.Ordinal), listed.Order(StringComparer.Ordinal));

        static bool IsForWindows(JsonElement package) => package.TryGetProperty("runtime", out _)
            || (package.TryGetProperty("runtimeTargets", out var files) && files.EnumerateObject().Any(file => file.Name.StartsWith("runtimes/win-x64/", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_release_does_not_say_in_which_folder_it_was_built()
    {
        var configuration = typeof(App).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration;
        Assert.SkipUnless(configuration == "Release", "Only releases leave the folder out. While developing, debuggers need it.");

        // Test programs hold files from the test library, with the folder it's in. Nobody downloads them.
        string[] programs = [.. Directory.GetFiles(AppContext.BaseDirectory, "MacBoot*.dll")
            .Where(program => !program.EndsWith(".Tests.dll", StringComparison.Ordinal) && !program.EndsWith("TestKit.dll", StringComparison.Ordinal))];
        Assert.Contains(programs, program => Path.GetFileName(program) == "MacBoot.dll");
        Assert.NotEmpty(programs.SelectMany(SourceFiles));
        Assert.All(programs, program =>
        {
            Assert.All(DebugFiles(program), file => Assert.Equal(Path.GetFileName(file), file));
            Assert.All(SourceFiles(program), file => Assert.StartsWith("/_/", file, StringComparison.Ordinal));
        });

        // And in case it's in a place that nobody thought of.
        Assert.All(programs, program => Assert.All(new[] { Encoding.UTF8, Encoding.Unicode }, encoding =>
            Assert.Equal(-1, File.ReadAllBytes(program).AsSpan().IndexOf(encoding.GetBytes(Project)))));
    }

    /// <summary>A program can name the file with its line numbers. When they're inside the program, that name has no folder.</summary>
    private static List<string> DebugFiles(string program)
    {
        using var reader = new PEReader(File.OpenRead(program));
        return [.. from entry in reader.ReadDebugDirectory()
                   where entry.Type == DebugDirectoryEntryType.CodeView
                   select reader.ReadCodeViewDebugDirectoryData(entry).Path];
    }

    /// <summary>The line numbers belong to source files, which are named with their folders.</summary>
    private static List<string> SourceFiles(string program)
    {
        using var reader = new PEReader(File.OpenRead(program));
        var files = new List<string>();
        foreach (var entry in reader.ReadDebugDirectory().Where(entry => entry.Type == DebugDirectoryEntryType.EmbeddedPortablePdb))
        {
            using var lines = reader.ReadEmbeddedPortablePdbDebugDirectoryData(entry);
            var metadata = lines.GetMetadataReader();
            files.AddRange(from document in metadata.Documents select metadata.GetString(metadata.GetDocument(document).Name));
        }

        return files;
    }
}
