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
    /// <param name="request">The installer and the drive that the user confirmed.</param>
    /// <param name="askWindow">
    /// Called while this process holds the drive, before anything else is done with it. Returns when the window has checked
    /// that it's still the drive that the user confirmed, and throws otherwise.
    /// </param>
    /// <param name="progress">Told how far each step is.</param>
    /// <param name="cancel">Stops the job safely at any point.</param>
    public void Run(InstallerRequest request, Action askWindow, IProgress<BuildProgress>? progress, CancellationToken cancel)
    {
        // Opening the package checks Apple's signature, and keeps other programs from changing the file until the end.
        using var package = _open(request.Installer);
        var builder = new InstallerBuilder(package, progress);
        using var drive = _drives.Hold(request.Drive, request.Installer);
        if (request.Drive.Size < builder.RequiredSize)
        {
            throw new MacBootException(Problems.DriveTooSmall(builder.RequiredSize, request.Drive.Size));
        }

        // The window has held the drive since before the user confirmed it, and it still does. So if nothing has changed for
        // the window, both processes hold the same drive. From here on, this one notices by itself.
        askWindow();

        // Checking the installer takes minutes. Whatever keeps the drive from being erased should show before that. Nothing
        // is written here, and then the drive is let go again. That makes Windows look at what's on it, so a card that was
        // swapped too quickly for Windows shows its own name now, and not that of the card the user confirmed.
        drive.OpenForErasing(cancel).Dispose();
        drive.RequireVolumes(request.VolumeNames);
        builder.Prepare(cancel);

        // Opening it once more checks everything about the drive again, right before the first write.
        drive.RequireVolumes(request.VolumeNames);
        using var device = drive.OpenForErasing(cancel);
        builder.Write(device, cancel);
        builder.Verify(device, cancel);
    }
}
