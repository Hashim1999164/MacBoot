using System.Reflection;
using System.Reflection.PortableExecutable;

namespace MacBoot.Installer.Tests;

/// <summary>About the program files themselves, as people download them.</summary>
public class ReleaseTests
{
    [Fact]
    public void A_release_does_not_say_in_which_folder_it_was_built()
    {
        var configuration = typeof(InstallerJob).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration;
        Assert.SkipUnless(configuration == "Release", "Only releases leave the folder out. While developing, debuggers need it.");
        var programs = Directory.GetFiles(AppContext.BaseDirectory, "MacBoot.*.dll");
        Assert.NotEmpty(programs);
        Assert.All(programs, program => Assert.All(DebugFiles(program), file => Assert.StartsWith("/_/", file, StringComparison.Ordinal)));
    }

    /// <summary>Every program names the file with its line numbers, and that name begins with the folder of the source.</summary>
    private static List<string> DebugFiles(string program)
    {
        using var reader = new PEReader(File.OpenRead(program));
        return [.. from entry in reader.ReadDebugDirectory()
                   where entry.Type == DebugDirectoryEntryType.CodeView
                   select reader.ReadCodeViewDebugDirectoryData(entry).Path];
    }
}
