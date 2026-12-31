namespace MacBoot.Core;

/// <summary>How MacBoot writes the name of a macOS.</summary>
public static class MacName
{
    /// <summary>
    /// For example "macOS Golden Gate 27.3.1". Since macOS 27, Apple's own name holds the number too, and
    /// "macOS 27 Golden Gate 27.3.1" would say it twice.
    /// </summary>
    public static string With(string name, string version) => string.Join(' ', name.Split(' ').Where(word => word != version.Split('.')[0]).Append(version));
}
