# MacBoot: make a bootable macOS USB installer on Windows

[![Build and test](https://github.com/Hashim1999164/MacBoot/actions/workflows/ci.yml/badge.svg)](https://github.com/Hashim1999164/MacBoot/actions/workflows/ci.yml)

MacBoot is a free, open-source program for Windows 10 and 11. It downloads macOS from Apple and turns it into a bootable USB drive, for Intel Macs and for Macs with Apple silicon. It uses Apple's `.pkg` file, `InstallAssistant.pkg`, directly on an ordinary Windows laptop. You don't need another Mac, a virtual machine or the command line.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="site/images/window-dark.png">
  <img src="site/images/window-light.png" width="582" alt="MacBoot's window in Windows 11. A USB drive and the installer for macOS Golden Gate 27.3.1 are chosen.">
</picture>

> **It works on real hardware.** A drive with macOS 27, made on an ordinary Windows laptop, started a MacBook Air with an M1 chip and installed macOS on it. The older versions of macOS are made the same way, but nobody has started a Mac from one of those yet. [You can help to find out.](#help)

**[Download](https://github.com/Hashim1999164/MacBoot/releases)** · **[Step-by-step guide](https://hashim1999164.github.io/MacBoot/guide/)** · **[Troubleshooting](docs/TROUBLESHOOTING.md)** · **[Questions](#questions)**

## Download

1. Get `MacBoot-…-win-x64.zip` from the [releases](https://github.com/Hashim1999164/MacBoot/releases).
2. Right-click it and choose "Extract All".
3. Open the folder and start `MacBoot.exe`. Nothing gets installed.

Windows will warn you, because MacBoot isn't signed with a certificate yet. If it says "Windows protected your PC", choose "More info", then "Run anyway". Do that only with a file from the page above. [This is how to check it.](docs/TROUBLESHOOTING.md#is-my-download-the-real-one)

## How to make a macOS USB installer on Windows

1. **Get Apple's installer.** Start MacBoot, click "Download from Apple" and choose a version. It has 12 to 18 GB. You can pause and go on later, also after a restart. If you have an `InstallAssistant.pkg` already, choose that file instead. MacBoot checks Apple's signature on it, wherever you got it.
2. **Plug in a USB drive** with at least 16 GB for macOS 11 to 13, or 32 GB for macOS 14 and newer. Everything on it will be erased.
3. **Choose the drive and click "Create Installer".** MacBoot shows you the drive once more before it erases anything. Then Windows asks for permission.
4. **Wait until it says "Installer created",** and eject the drive. MacBoot has read everything back by then and compared it.
5. **Start the Mac from it.** On a Mac with Apple silicon (M1 and later), turn the Mac off, plug the drive in, and hold the power button until the startup options appear. On an Intel Mac, plug the drive in, turn the Mac on and hold the Option (⌥) key. Intel Macs from 2018 to 2020 may have to [allow starting from USB](https://support.apple.com/102522) first.

The [step-by-step guide](https://hashim1999164.github.io/MacBoot/guide/) has pictures of every step.

## Which versions of macOS

| macOS | Intel Mac | Mac with Apple silicon | USB drive |
| --- | --- | --- | --- |
| Big Sur 11, Monterey 12, Ventura 13 | experimental | experimental | 16 GB |
| Sonoma 14, Sequoia 15, Tahoe 26 | experimental | experimental | 32 GB |
| Golden Gate 27 | doesn't run there | **supported** | 32 GB |
| High Sierra 10.13, Mojave 10.14, Catalina 10.15 | not yet | don't run there | |

"Supported" means that a real Mac has started from such a drive. "Experimental" means that everything is built, but nobody has started a Mac from it yet. [Compatibility](docs/COMPATIBILITY.md) has the details, and every result on real hardware.

MacBoot goes by what's in Apple's package and not by the number of the version. So it's also made for versions that aren't out yet, [as far as that's possible](docs/FEASIBILITY.md#a-macos-that-macboot-doesnt-know).

## What works

| | |
| --- | --- |
| Recognise Apple's installers for macOS 11 to 27, read version and build, check Apple's signature | tested with Apple's real files |
| Unpack the installer app for macOS 11 to 27, and the startup files for Intel Macs for macOS 11 to 26 | tested with Apple's real files |
| Unpack the recovery system that an Intel Mac starts from | tested with Apple's real one for Monterey |
| Write the drive: partition table, FAT32, HFS+, startup files | tested with the complete installers of Monterey 12.7.4 and Golden Gate 27.3.1. Apple's own tools accept the result |
| Read everything back and compare it | tested with the same two |
| Find USB drives on Windows, refuse all others, write to them | tested, also with a real USB stick on an ordinary laptop |
| The window: choose a drive and an installer, erase, follow the progress, cancel, eject | tested in Windows 11 |
| Start a Mac from the drive and install macOS | works with macOS 27 on a MacBook Air with an M1 chip. Not tried yet with Intel Macs and with macOS 11 to 26 |
| Download from Apple: list all versions from macOS 11 to 27, use the whole speed of the connection, check every piece, pause and go on | tested with Apple's servers |

## The hard parts

Windows has no tool for any of this, so MacBoot does it all by itself, in C#. It doesn't start other programs, install drivers or use a hidden Linux or macOS.

- **Apple's `.pkg` file, straight on Windows.** The package holds a disk image, which holds more archives and images. MacBoot reads all of them (XAR, UDIF, HFS+, cpio, pbzx) as one stream, without unpacking 18 GB to your disk first.
- **Writing HFS+.** Windows can't write the filesystem of a Mac installer. MacBoot has its own writer. macOS and its `fsck_hfs` find nothing wrong with the result.
- **The recovery system of an Intel Mac.** Since macOS 12, Apple only ships it as a patch. MacBoot applies Apple's patch format (BXDIFF50) to rebuild the image that the Mac starts from, and compares it with Apple's checksum.
- **Apple's signatures and checksums.** MacBoot checks the signature on the package, the signed manifest and the chunk lists before it erases anything.
- **A download that picks up where it stopped.** Six pieces at once, each compared with Apple's SHA-256 checksum as it arrives. After an interruption, MacBoot checks what's there and only gets the rest.
- **Not erasing the wrong disk.** It notices when a drive is swapped for one with the same name, size and serial number, even in the last moment.
- **A proof at the end.** It reads the whole drive back and compares every byte of every file.

[Feasibility](docs/FEASIBILITY.md) describes the formats and where each fact comes from. [Filesystems](docs/FILESYSTEMS.md) says what exactly is written.

## How it keeps your disks safe

- It only offers removable USB drives. External hard drives, internal disks and the disk Windows is on are never offered.
- If it can't find out everything about a drive, it treats the drive as unsafe.
- It never picks a drive for you, and shows name and size before it erases one.
- It checks that it's still the same drive right before the first write.

## Questions

**Can I really make a macOS installer without a Mac?**
Yes, that's what MacBoot is for. Apple's own tool, `createinstallmedia`, only runs on macOS, and Windows can't write the kind of volume that a Mac installer needs (HFS+). MacBoot writes it by itself. With macOS 27, a real Mac has started from the result and installed macOS.

**Does it work for Macs with an M1 chip or later?**
Yes. macOS 27 was installed on a MacBook Air with an M1 chip from one of its drives. macOS 11 to 26 are made for them too, but nobody has tried those yet. The same drive also works for Intel Macs, except with macOS 27, which doesn't run on those. MacBoot shows which Macs an installer is for.

**What if a new macOS comes out?**
MacBoot doesn't go by the version, so it should take the new installer as it is. If Apple has changed too much, MacBoot says so before it erases anything.

**Can I install macOS on an ordinary PC with it?**
No. The drive is Apple's own installer for Macs, and Apple's licence only allows macOS on Apple's computers.

**Is it like Rufus?**
The idea is the same: one small window that makes a bootable USB drive. Rufus is made for Windows and Linux, MacBoot only for macOS. The two projects have no connection.

**Can't I just write a disk image to the drive?**
Only if you have an image of a finished installer drive, and Apple doesn't offer one. Its download is a package that first has to be unpacked and put together. MacBoot does that.

**Can I open a `.pkg` file on Windows with it?**
It's made for one kind: Apple's `InstallAssistant.pkg` for macOS 11 and newer. MacBoot turns that into a USB drive. It doesn't install or unpack other packages.

**Where does it download macOS from?**
From Apple's own servers, over HTTPS, and only when you click "Download from Apple". It reads the list of versions from Apple's catalog, so new ones appear by themselves. MacBoot itself contains none of Apple's files.

**Why doesn't MacBoot show my external hard drive?**
On purpose. People keep their files on those, and Windows can't tell an empty one from the one with the backups. Use a USB stick.

**Windows doesn't show the finished drive. Is it broken?**
No. Windows can't read drives made for a Mac. MacBoot read everything back and compared it before it said "Installer created".

**What does it cost, and what does it know about me?**
Nothing, and nothing. MacBoot has no accounts, no ads and no statistics, and it sends nothing about you to anybody. It goes online only when you click "Download from Apple", and then only to Apple. It even keeps Windows from sending a report to Microsoft if it should crash. It writes a log each time it's started and keeps the last ten in `%LOCALAPPDATA%\MacBoot\logs`. They stay on the PC and contain no serial numbers and no folder names.

## Help

The most useful thing you can do needs no programming: **make a drive, try it on a Mac, and [tell what happened](https://github.com/Hashim1999164/MacBoot/issues/new?template=hardware-test.yml)**, also if it didn't work. What's missing most are Intel Macs and macOS 11 to 26.

Do you want to change something? [Contributing](CONTRIBUTING.md) explains how, and which rules every change has to follow. If you found a way to make MacBoot erase the wrong drive, please [report it privately](SECURITY.md).

## Building it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). It builds on Windows, macOS and Linux.

```bash
dotnet build
```

```bash
dotnet test
```

This makes the program for 64-bit Windows 10 and 11, with everything it needs in one folder:

```bash
dotnet publish src/MacBoot.UI -c Release -r win-x64 -o artifacts/win-x64
```

## Documents

| | |
| --- | --- |
| [Troubleshooting](docs/TROUBLESHOOTING.md) | what every message means, and what to do |
| [Compatibility](docs/COMPATIBILITY.md) | macOS versions, Macs, and results on real hardware |
| [Changes](CHANGELOG.md) | what's new in each version |
| [Specification](docs/SPEC.md) | what MacBoot is meant to be |
| [Feasibility](docs/FEASIBILITY.md) | how an installer drive works, what is proven and what isn't |
| [Architecture](docs/ARCHITECTURE.md) | how the program is built |
| [Filesystems](docs/FILESYSTEMS.md) | what exactly is written to a drive |
| [Testing](docs/TESTING.md) | how to test, and what each test can't prove |
| [Contributing](CONTRIBUTING.md), [Rules](CLAUDE.md) | how to help, and what every change has to follow |

## Licence

MacBoot is licensed under the [GNU General Public License, version 3 or later](LICENSE), with one [additional permission](ADDITIONAL-PERMISSION.md). [Third-party notices](THIRD-PARTY-NOTICES.md) lists the work of others that it uses.

MacBoot contains none of Apple's files. The macOS installers belong to Apple and stay under Apple's licence. Apple, Mac and macOS are trademarks of Apple Inc. This project has no connection with Apple.
