using MacBoot.Core;
using MacBoot.Filesystems.HfsPlus;

namespace MacBoot.Installer;

/// <summary>One thing to put on the drive: a file that can be opened once, a link with a target, or a folder with neither.</summary>
public sealed record MediaItem(string Path, HfsPlusAttributes Attributes, long Size = 0, Func<Stream>? Open = null, string? Target = null)
{
    public bool IsFolder => Open is null && Target is null;

    /// <summary>A file that MacBoot writes itself, because Apple's package doesn't hold a finished one.</summary>
    internal static MediaItem FromValues(string path, HfsPlusAttributes attributes, Dictionary<string, string> values)
    {
        var contents = PropertyList.Write(values);
        return new MediaItem(path, attributes, contents.Length, () => new MemoryStream(contents));
    }
}
