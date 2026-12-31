# Changes

## 0.3.0

**MacBoot downloads macOS by itself.** Click "Download from Apple", choose a version, and MacBoot gets it from Apple's servers.

- The list has every version from macOS 11 to 27 that Apple offers as one package. It comes from Apple each time, so new versions appear by themselves.
- The download uses the whole speed of the connection. You can pause it, and it goes on after a lost connection or a restart.
- Every piece is compared with Apple's checksum when it arrives.
- The window shows the elapsed and the remaining time, for the download and for making the drive.

**macOS 27 is supported on Macs with Apple silicon.** A drive that MacBoot 0.2.0 made on an ordinary Windows laptop, with a real USB stick, started a MacBook Air with an M1 chip and installed macOS 27 on it.

- MacBoot no longer calls macOS 27 experimental.
- macOS 11 to 26 stay experimental, and so do all versions on Intel Macs. They're made the same way, but nobody has started a Mac from one yet.

**Tested:** the list, and a part of a download with a pause, in the real window on Windows with Apple's servers. A download of macOS 27.3.1 that was damaged and interrupted on purpose, and came out the same as the original. A complete drive with macOS 27.3.1 in Windows 11, in a virtual PC: every file is the same as in Apple's package.

**Not tested:** a complete download from zero, starting an Intel Mac, and starting any Mac with macOS 11 to 26.

**Not possible yet:** macOS 10.15 and older, because Apple packs them differently.

## 0.2.0

**macOS 27 Golden Gate, and Macs with Apple silicon.** It's still a test version: no Mac has started from one of its drives yet.

- MacBoot makes drives with macOS 27. They're for Macs with Apple silicon, because macOS 27 doesn't run on Intel Macs.
- Drives with macOS 11 to 26 are made for both kinds of Macs. They already held everything that a Mac with Apple silicon looks for.
- MacBoot goes by what's in Apple's package, not by the version. So it also takes installers of macOS versions that come out later, as long as Apple signs and packs them like all others since macOS 11. If one is packed differently inside, MacBoot says that it's newer than MacBoot.
- The window says which Macs an installer is for, and at the end how to start each kind from the drive.
- A package that has only some of the startup files for Intel Macs is refused before anything is erased.

**Tested** in Windows 11, in a virtual PC with virtual USB sticks: complete drives with macOS 27.3.1. Every file on them is the same as in Apple's package, and Apple's own tools accept the drives. Apple's installers for macOS 11, 12, 13, 14, 15, 26 and 27 were read with the new version.

**Not tested:** starting a Mac from the drive, with an Intel processor or with Apple silicon. Real USB sticks, Windows 10 and PCs that aren't virtual.

## 0.1.0

The first version to try. **It's an early test version:** no Mac has started from one of its drives yet.

MacBoot turns Apple's macOS installer, the file `InstallAssistant.pkg`, into a USB drive for Intel Macs. It runs on Windows 10 and 11, 64-bit, and nothing gets installed.

### What it does

- Reads Apple's installers for macOS 11 Big Sur to macOS 26 Tahoe, and checks Apple's signature and checksums before it erases anything.
- Writes the drive by itself, with a partition table, a FAT32 and an HFS+ volume, the installer app and the recovery system that a Mac starts from. It uses no other programs.
- Reads the finished drive back and compares it.
- Only offers removable USB drives, never picks one for you, and stops if the drive isn't exactly the one you confirmed.
- Follows Windows's light or dark setting, works with the keyboard alone, and up to 200% scaling.
- Sends nothing to anybody.

### What was tested

- Windows 11, in a virtual PC with virtual USB sticks: complete drives with macOS Monterey 12.7.4. Every file on them is the same as in Apple's package, and Apple's own tools accept the drives.
- Unplugging, swapping, encrypting, write-protecting and wearing out the drive, and cancelling and killing MacBoot at bad moments. [The full list](https://github.com/Hashim1999164/MacBoot/blob/main/docs/TESTING.md#what-was-tried).

### What wasn't

- **Starting a Mac from the drive.**
- Real USB sticks and card readers, Windows 10, and PCs that aren't virtual.
- Making whole drives with other versions than Monterey. Their installers were only checked and unpacked.

### What's missing

- The download from Apple. You need the installer as a file.
- macOS 10.13 to 10.15, and Macs with Apple silicon.
- A signature. Windows warns about an "unknown publisher".
