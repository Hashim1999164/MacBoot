using System.Runtime.InteropServices;

namespace MacBoot.TestKit;

/// <summary>Wine runs Windows programs on other systems. It differs from Windows in ways that matter to a few tests.</summary>
public static class Wine
{
    /// <summary>Only Wine has this function: https://github.com/wine-mirror/wine/blob/master/dlls/ntdll/ntdll.spec</summary>
    public static bool IsRunning { get; } = OperatingSystem.IsWindows() && NativeLibrary.TryGetExport(NativeLibrary.Load("ntdll.dll"), "wine_get_version", out _);
}
