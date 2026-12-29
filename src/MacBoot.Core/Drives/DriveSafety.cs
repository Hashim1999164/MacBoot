namespace MacBoot.Core.Drives;

/// <summary>Whether MacBoot may erase a drive, and if not, why.</summary>
public enum DriveVerdict
{
    /// <summary>A removable USB drive that nothing important is on.</summary>
    Usable,

    /// <summary>Something about the drive couldn't be read, so it might be anything.</summary>
    Unknown,

    /// <summary>Built into the computer, or connected in another way than USB.</summary>
    NotUsb,

    /// <summary>An external hard drive or SSD. These tend to hold backups.</summary>
    NotRemovable,

    /// <summary>Windows, MacBoot or the chosen installer is on it.</summary>
    InUse,

    WriteProtected,
}

/// <summary>The one place that decides which drives may be erased. It says yes only when every single fact allows it.</summary>
public static class DriveSafety
{
    /// <param name="disksInUse">
    /// Numbers of the disks that Windows starts from, that Windows and MacBoot run from, and that hold the chosen
    /// installer. Null when that couldn't be found out, and then no drive is safe.
    /// </param>
    public static DriveVerdict Judge(DriveFacts drive, IReadOnlySet<uint>? disksInUse)
    {
        if (drive.IsUsb == false)
        {
            return DriveVerdict.NotUsb;
        }

        if (drive.IsRemovable == false)
        {
            return DriveVerdict.NotRemovable;
        }

        if (drive.IsUsb is null || drive.IsRemovable is null || drive.IsWritable is null || drive.Number is not { } number || disksInUse is null
            || drive.MediaChanges is null || drive.Volumes is null || drive.Identity is not { Size: > 0 } || drive.SectorSize is not (512 or 4096))
        {
            return DriveVerdict.Unknown;
        }

        return disksInUse.Contains(number) ? DriveVerdict.InUse
            : drive.IsWritable == false ? DriveVerdict.WriteProtected
            : DriveVerdict.Usable;
    }
}
