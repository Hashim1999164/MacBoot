using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Windows.Win32;

namespace MacBoot.Storage;

/// <summary>The window's end of the connection to the process with administrator rights.</summary>
[SupportedOSPlatform("windows10.0")]
public static class AdministratorPipe
{
    /// <summary>
    /// Creates a pipe that only programs with administrator rights can open. Without this, everybody on the PC could listen
    /// in, and any program of this user could answer in place of the worker. Source:
    /// https://learn.microsoft.com/windows/win32/ipc/named-pipe-security-and-access-rights
    /// </summary>
    public static NamedPipeServerStream Create(string name)
    {
        var rights = new PipeSecurity();
        rights.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, rights);
    }

    /// <summary>The process at the other end, or null when Windows doesn't say.</summary>
    public static int? ClientOf(NamedPipeServerStream pipe) => PInvoke.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var id) ? (int)id : null;
}
