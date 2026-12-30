using System.Runtime.Versioning;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace MacBoot.Storage;

/// <summary>A plain message from Windows itself, for the one case in which MacBoot can't open its own window.</summary>
public static class StartupMessage
{
    [SupportedOSPlatform("windows10.0")]
    public static void Show(string text) => PInvoke.MessageBox(HWND.Null, text, "MacBoot", MESSAGEBOX_STYLE.MB_ICONERROR);
}
