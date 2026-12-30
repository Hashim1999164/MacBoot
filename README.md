# MacBoot

MacBoot is a Windows program that turns an official macOS installer from Apple into a bootable USB drive. No other Mac is needed. It's free and open source.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/window-dark.png">
  <img src="docs/images/window-light.png" width="582" alt="MacBoot's window in Windows 11. A USB drive and an installer for macOS Monterey are chosen, and a line says that this version hasn't been tested on a real Mac yet.">
</picture>

> **MacBoot isn't ready to use.** It makes complete drives in Windows 11, but so far only on virtual USB sticks in a virtual PC, and no Mac has started from one of its drives.

## What works

| | |
| --- | --- |
| Recognise Apple's installers for macOS 11 to 27, read version and build, check Apple's signature | tested with Apple's real files |
| Unpack the installer app and the startup files for macOS 11 to 26 on Intel Macs | tested with Apple's real files |
| Unpack the recovery system that a Mac starts from | tested with Apple's real one for Monterey |
| Write the drive: partition table, FAT32, HFS+, startup files | tested with a complete Monterey installer. Apple's own tools accept the result |
| Read everything back and compare it | tested with the same installer |
| Find USB drives on Windows, refuse all others, write to them | tested in Windows 11, in a virtual PC with virtual USB sticks |
| The window: choose a drive and an installer, erase, follow the progress, cancel, eject | tested in Windows 11, in a virtual PC with virtual USB sticks |
| Download from Apple | not built yet |

[Compatibility](docs/COMPATIBILITY.md) lists every macOS version. None is called Supported before a real Mac has started from its drive.

## How it keeps your disks safe

- It only offers removable USB drives. External hard drives, internal disks and the disk Windows is on are never offered.
- If it can't find out everything about a drive, it treats the drive as unsafe.
- It never picks a drive for you, and shows name and size before it erases one.
- It checks that it's still the same drive right before the first write.

## What it does with your data

MacBoot sends nothing to anybody. It has no accounts, no statistics and no ads, and it keeps Windows from sending a report to Microsoft if it should ever crash.

It writes a log for each time it's started, and keeps the last ten in `%LOCALAPPDATA%\MacBoot\logs`. They stay on the PC and contain no serial numbers and no folder names.

## Building it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). It builds on Windows, macOS and Linux.

```bash
dotnet build
```

```bash
dotnet test
```

This makes the program for 64-bit Windows 10 and 11:

```bash
dotnet publish src/MacBoot.UI -c Release -r win-x64 -o artifacts/win-x64
```

Copy the whole folder to a PC and start `MacBoot.exe`. Nothing has to be installed. The two DLLs have to stay next to it. When it's about to write a drive, Windows asks for permission in the name of an "unknown publisher", because MacBoot isn't signed yet.

## Documents

| | |
| --- | --- |
| [Specification](docs/SPEC.md) | what MacBoot is meant to be |
| [Feasibility](docs/FEASIBILITY.md) | how an installer drive works, what is proven and what isn't |
| [Compatibility](docs/COMPATIBILITY.md) | macOS versions, Macs, and results on real hardware |
| [Architecture](docs/ARCHITECTURE.md) | how the program is built |
| [Filesystems](docs/FILESYSTEMS.md) | what exactly is written to a drive |
| [Testing](docs/TESTING.md) | how to test, and what each test can't prove |
| [Contributing](CONTRIBUTING.md) | how to help |
| [Rules](CLAUDE.md) | what every change has to follow |

## Licence

MacBoot is licensed under the [GNU General Public License, version 3 or later](LICENSE). [Third-party notices](THIRD-PARTY-NOTICES.md) lists the work of others that it uses.

MacBoot contains none of Apple's files. The macOS installers belong to Apple and stay under Apple's licence. Apple, Mac and macOS are trademarks of Apple Inc. This project has no connection with Apple.
