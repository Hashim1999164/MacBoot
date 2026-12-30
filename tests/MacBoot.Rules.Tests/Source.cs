using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace MacBoot.Rules.Tests;

/// <summary>One file of this repository, as the rules see it.</summary>
/// <param name="Path">Relative to the repository, with forward slashes.</param>
internal sealed record Source(string Path, string Text)
{
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>Everything the app is made of. Tests and developer tools are free to do more.</summary>
    public static IReadOnlyList<Source> App { get; } = Read("src", ".cs", ".axaml", ".csproj", ".txt", ".json", ".manifest");

    public static IEnumerable<Source> Code => App.Where(file => file.Path.EndsWith(".cs", StringComparison.Ordinal));

    public static IEnumerable<Source> Views => App.Where(file => file.Path.EndsWith(".axaml", StringComparison.Ordinal));

    /// <summary>Everything that belongs to the window.</summary>
    public static IEnumerable<Source> Window => App.Where(file => file.Path.StartsWith("src/MacBoot.UI/", StringComparison.Ordinal));

    public static IEnumerable<Source> Tools { get; } = Read("tools", ".cs");

    public static string Root { get; } = FindRoot();

    /// <summary>The text without comments, so that explaining a forbidden thing isn't forbidden.</summary>
    public string Statements => Regex.Replace(Text, @"(?<!:)//[^\n]*|<!--.*?-->", string.Empty, RegexOptions.Singleline);

    public static string ReadFile(string path) => File.ReadAllText(System.IO.Path.Combine(Root, path));

    /// <summary>Fails with a list of every place that matches, unless its file is one of the exceptions.</summary>
    public static void Forbid(IEnumerable<Source> files, string pattern, string because, params string[] exceptions)
    {
        var expression = new Regex(pattern, RegexOptions.CultureInvariant);
        var found = from file in files
                    where !exceptions.Contains(file.Name) && !exceptions.Any(folder => folder.EndsWith('/') && file.Path.StartsWith(folder, StringComparison.Ordinal))
                    from Match match in expression.Matches(file.Statements)
                    select $"{file.Path}: {match.Value.Trim()}";
        var places = found.ToList();
        Assert.True(places.Count == 0, $"{because}\n{string.Join('\n', places)}");
    }

    private static List<Source> Read(string folder, params string[] extensions)
    {
        var start = System.IO.Path.Combine(FindRoot(), folder);
        return [.. from path in Directory.EnumerateFiles(start, "*", SearchOption.AllDirectories)
                   let relative = System.IO.Path.GetRelativePath(FindRoot(), path).Replace('\\', '/')
                   where extensions.Contains(System.IO.Path.GetExtension(path)) && !Regex.IsMatch(relative, "/(bin|obj)/")
                   select new Source(relative, File.ReadAllText(path))];
    }

    private static string FindRoot([CallerFilePath] string here = "")
    {
        // Next to the built tests on a build server, or where the source was compiled on a developer's PC.
        foreach (var start in new[] { AppContext.BaseDirectory, System.IO.Path.GetDirectoryName(here)! })
        {
            for (var folder = new DirectoryInfo(start); folder is not null; folder = folder.Parent)
            {
                if (File.Exists(System.IO.Path.Combine(folder.FullName, "CLAUDE.md")) && Directory.Exists(System.IO.Path.Combine(folder.FullName, "src")))
                {
                    return folder.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("The repository wasn't found.");
    }
}
