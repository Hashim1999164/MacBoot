namespace MacBoot.Core;

/// <summary>Every message MacBoot can show when something goes wrong.</summary>
public static class Problems
{
    public static Problem NotAPackage { get; } = new("not-a-package",
        "This file isn't an installer package.",
        "It may be a different kind of file with a .pkg name.",
        "Choose the InstallAssistant.pkg file that Apple provides for macOS.");

    public static Problem NotAnInstaller { get; } = new("not-an-installer",
        "This package doesn't install macOS.",
        "Many Mac apps and updates also come as .pkg files.",
        "Choose the InstallAssistant.pkg file that Apple provides for macOS.");

    public static Problem OldInstaller { get; } = new("old-installer",
        "This installer is for a version of macOS that MacBoot can't use yet.",
        "Installers older than macOS Big Sur (11) are built in a different way.",
        "Choose macOS Big Sur or a newer version.");

    public static Problem DamagedPackage { get; } = new("damaged-package",
        "This installer is damaged.",
        "The download may have been interrupted, or the file changed after it was downloaded.",
        "Delete the file and download it again.");

    public static Problem UntrustedPackage { get; } = new("untrusted-package",
        "This package isn't signed by Apple.",
        "It may have been changed, or it may come from somewhere other than Apple.",
        "Download the installer from Apple instead.");

    public static Problem UnknownInstaller { get; } = new("unknown-installer",
        "MacBoot doesn't recognise the contents of this macOS installer.",
        "It may be newer than this version of MacBoot.",
        "Check for a newer version of MacBoot, or choose another macOS version.");

    public static Problem FileUnreadable { get; } = new("file-unreadable",
        "The installer file can't be read.",
        "It may have been moved, or another program may be using it.",
        "Close other programs that use the file, or copy it to this PC, then choose it again.");

    public static Problem DrivesUnknown { get; } = new("drives-unknown",
        "Windows didn't tell MacBoot which drives are connected.",
        "A drive may have stopped responding.",
        "Unplug the USB drive and plug it back in. If that doesn't help, restart the PC.");

    public static Problem DriveGone { get; } = new("drive-gone",
        "The USB drive was disconnected.",
        "It may have been unplugged, its connection may be loose, or the PC may have gone to sleep.",
        "Plug it back in, choose it again, and leave it connected until MacBoot has finished.");

    public static Problem DriveChanged { get; } = new("drive-changed",
        "This isn't the drive you confirmed.",
        "The USB drive was swapped or changed since you chose it.",
        "Choose the drive again.");

    public static Problem DriveNotAllowed { get; } = new("drive-not-allowed",
        "MacBoot won't erase this drive.",
        "Windows, MacBoot or the installer may be on it, or it may not be a removable USB drive.",
        "Choose another USB drive.");

    public static Problem DriveBusy { get; } = new("drive-busy",
        "Another program is using the USB drive.",
        "A window or a file on the drive may still be open.",
        "Close everything that uses the drive, then try again.");

    public static Problem DriveBlocked { get; } = new("drive-blocked",
        "Windows stopped MacBoot from writing to the USB drive.",
        "Security software, another program, or a rule set by your company may be protecting the drive.",
        "Allow MacBoot in your security software and close other programs, then try again. On a company PC, ask the people who manage it.");

    public static Problem DriveEncrypted { get; } = new("drive-encrypted",
        "The USB drive is encrypted.",
        "BitLocker, or a similar program, protects the drive and doesn't let MacBoot overwrite it.",
        "Right-click the drive in File Explorer and choose Format, which removes the encryption and all files. Then try again.");

    public static Problem DriveWriteProtected { get; } = new("drive-write-protected",
        "The USB drive is write-protected.",
        "It may have a small lock switch, or Windows may be set to keep USB drives read-only.",
        "Slide the switch to unlock the drive, or use another one. On a company PC, ask the people who manage it.");

    public static Problem PermissionDenied { get; } = new("permission-denied",
        "Windows didn't allow MacBoot to write to the USB drive.",
        "Writing a drive needs administrator permission.",
        "Try again and choose Yes when Windows asks.");

    public static Problem WriteFailed { get; } = new("write-failed",
        "Writing to the USB drive failed.",
        "The drive may have been unplugged, or it may be faulty.",
        "Plug the drive into another USB port and try again. If it keeps failing, use another drive.");

    public static Problem VerificationFailed { get; } = new("verification-failed",
        "The USB drive doesn't contain what MacBoot wrote to it.",
        "The drive may be faulty, or its real size may be smaller than it claims.",
        "Don't use this drive to install macOS. Try again with another drive.");

    public static Problem WorkerStopped { get; } = new("worker-stopped",
        "The part of MacBoot that writes the drive stopped unexpectedly.",
        "Windows or another program may have closed it. The USB drive isn't finished.",
        "Try again with the same drive.");

    public static Problem AppleUnreachable { get; } = new("apple-unreachable",
        "MacBoot can't reach Apple's servers.",
        "The PC may be offline, or a firewall may be in the way.",
        "Check the internet connection, then try again. A download goes on from where it stopped.");

    public static Problem AppleAnswerUnknown { get; } = new("apple-answer-unknown",
        "Apple's list of installers isn't what MacBoot expected.",
        "Apple may have changed it, or something between this PC and Apple may have changed the answer.",
        "Try again later, or check for a newer version of MacBoot.");

    public static Problem DownloadGone { get; } = new("download-gone",
        "Apple doesn't offer this installer any more.",
        "Apple removes older versions when newer ones come out.",
        "Go back and open the list again, then choose another version.");

    public static Problem DownloadChanged { get; } = new("download-changed",
        "Parts of the download don't match Apple's checksums.",
        "Something between this PC and Apple may be changing what's downloaded, or the PC's memory may be faulty.",
        "Try again, or use another internet connection.");

    public static Problem DownloadNotSaved { get; } = new("download-not-saved",
        "The download can't be saved in this folder.",
        "The drive may be full, the folder may be protected, or another program may be using the file.",
        "Choose another folder, or make room on the drive, then try again.");

    public static Problem FolderCannotHoldFile { get; } = new("folder-cannot-hold-file",
        "The drive with this folder can't hold a file this large.",
        "It's formatted as FAT32, and files on such a drive can't be larger than 4 GB.",
        "Choose a folder on another drive.");

    public static Problem Unexpected { get; } = new("unexpected",
        "Something went wrong inside MacBoot.",
        "This is a mistake in MacBoot, not something you did.",
        "Try again. If it keeps happening, send the log to the MacBoot project.");

    public static Problem Incomplete(long missingBytes) => new("incomplete-package",
        "This installer is incomplete.",
        $"{ByteSize.Format(missingBytes)} is missing from the end of the file, so the download probably stopped early.",
        "Download the installer again.");

    public static Problem FolderTooSmall(long needed, long available) => new("folder-too-small",
        "There isn't enough space for the download.",
        $"It needs {ByteSize.Format(needed)} more, and the drive with this folder has {ByteSize.Format(available)} left.",
        "Make room, or choose a folder on another drive.");

    public static Problem DriveTooSmall(long needed, long available) => new("drive-too-small",
        "The USB drive is too small.",
        $"This installer needs {ByteSize.Format(needed)}, and the drive holds {ByteSize.Format(available)}.",
        "Use a larger USB drive.");
}
