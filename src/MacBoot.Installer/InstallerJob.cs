using System.Runtime.Versioning;
using MacBoot.Core;
using MacBoot.Core.Drives;
using MacBoot.Packages;
using MacBoot.Storage;

namespace MacBoot.Installer;

/// <summary>
/// Creates one installer drive, from the package file to the checked drive. Writing to a drive needs administrator
/// rights, so this runs in a process of its own and trusts nothing the window found out before.
/// </summary>
public sealed class InstallerJob
{
    private readonly ConnectedDrives _drives;
    private readonly Func<string, MacInstallerPackage> _open;

    [SupportedOSPlatform("windows10.0")]
    public InstallerJob()
        : this(new ConnectedDrives(), MacInstallerPackage.Open)
    {
    }

    internal InstallerJob(ConnectedDrives drives, Func<string, MacInstallerPackage> open) => (_drives, _open) = (drives, open);

    /// <summary>Returns only when the drive is complete and everything on it was read back and compared.</summary>
    public void Run(InstallerRequest request, IProgress<BuildProgress>? progress, CancellationToken cancel)
    {
        // Opening the package checks Apple's signature, and keeps other programs from changing the file until the end.
        using var package = _open(request.Installer);
        var builder = new InstallerBuilder(package, progress);
        using var drive = _drives.Hold(request.Drive, request.Installer);
        if (drive.Size < builder.RequiredSize)
        {
            throw new MacBootException(Problems.DriveTooSmall(builder.RequiredSize, drive.Size));
        }

        // This takes minutes, so the drive is opened afterwards. That way it's checked right before the first write.
        builder.Prepare(cancel);
        using var device = drive.OpenForErasing(cancel);
        builder.Write(device, cancel);
        builder.Verify(device, cancel);
    }
}
