using System.ComponentModel;
using System.Text.RegularExpressions;
using MacBoot.Core;

namespace MacBoot.UI;

/// <summary>
/// Turns errors into notes for the log. The messages of Windows and .NET can contain folder names and the serial numbers of
/// drives, and those don't belong there. The kind of error, its number and the place in MacBoot say enough.
/// </summary>
internal static partial class ErrorNotes
{
    public static void Log(Exception error)
    {
        var code = error is MacBootException { Problem.Code: var problem } ? $"Problem \"{problem}\"" : "Unexpected error";
        var cause = error is MacBootException ? error.InnerException : error;
        Core.Log.Write(cause is null ? code : $"{code}\n{Describe(cause.ToString())}");
    }

    /// <summary>One line for the screen, such as "drive-gone, Windows error 433". People can pass it on, or search for it.</summary>
    public static string Code(MacBootException error)
    {
        var number = error.InnerException is { } cause ? WindowsNumber().Match(cause.ToString()).Groups[1].Value : string.Empty;
        return number.Length > 0 ? $"{error.Problem.Code}, Windows error {number}" : error.Problem.Code;
    }

    /// <summary>The text of an exception without its messages.</summary>
    internal static string Describe(string exception) =>
        string.Join('\n', exception.Split('\n').Select(line => KindOrPlace().Match(line).Value.TrimEnd()).Where(line => line.Length > 0));

    /// <summary>Either the class of an exception, with its number if it has one, or a line that begins with "at".</summary>
    [GeneratedRegex(@"^( ---> )?[\w.+`]+(Exception|Error)(?![\w.])( \([\w, ]+\))?|^   (at|--- End of) .*")]
    private static partial Regex KindOrPlace();

    [GeneratedRegex(@"Win32Exception \((?:0?x?[0-9A-Fa-f]{8}, )?(\d+)\)")]
    private static partial Regex WindowsNumber();
}
