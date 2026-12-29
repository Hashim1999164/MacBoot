namespace MacBoot.Core;

/// <summary>
/// Notes for troubleshooting. Nothing is stored here: whoever listens decides that. Never put a serial number, a device
/// path (it contains the serial number) or a folder path in a line.
/// </summary>
public static class Log
{
    public static event Action<string>? Written;

    public static void Write(string line) => Written?.Invoke(line);
}
