# Testing

## Everyday tests

```bash
dotnet test
```

They run on Windows, macOS and Linux, need no internet, no administrator rights and none of Apple's files, and take a few seconds. Each test project is also a program, which is handy where `dotnet test` can't run:

```bash
dotnet run --project tests/MacBoot.Packages.Tests
```

| Project | What it proves |
| --- | --- |
| `MacBoot.Rules.Tests` | The rules in [CLAUDE.md](../CLAUDE.md) marked **[test]** hold for the whole app |
| `MacBoot.Core.Tests` | Sizes, checksums, property lists, and every combination of facts about a drive |
| `MacBoot.Filesystems.Tests` | Partition tables, FAT32 and HFS+, read back by MacBoot and by DiscUtils; the order of names as measured on a Mac |
| `MacBoot.Packages.Tests` | Packages, disk images and compression, including damaged and hostile ones |
| `MacBoot.Installer.Tests` | A whole drive made in memory from a small package: written, checked, damaged on purpose, cancelled; the second process |
| `MacBoot.Storage.Tests` | Which drives are offered, what happens when one changes, locking, errors. Uses a make-believe Windows. |
| `MacBoot.UI.Tests` | The window: every page, button and question, with the mouse and with the keyboard alone, and how everything looks. Uses the same make-believe Windows, and nothing appears on the screen. |

`MacBoot.TestKit` makes the small packages, drives and the make-believe Windows. Nothing in it can get into the app: a rule test checks which projects the app uses.

.NET's tools and the test runner are Microsoft's and may send usage data to Microsoft. MacBoot itself never does. To turn it off, set `DOTNET_CLI_TELEMETRY_OPTOUT=1` and `TESTINGPLATFORM_TELEMETRY_OPTOUT=1`. `Directory.Build.targets` keeps Avalonia's packages from reporting every build.

### Seeing the window

On Windows, this starts it:

```bash
dotnet run --project src/MacBoot.UI
```

Everywhere, the tests can save a picture of every page, in light and dark and from 100% to 200%. The folder has to exist:

```bash
MACBOOT_PICTURES=/tmp/pictures dotnet test tests/MacBoot.UI.Tests
```

They show what's inside the window, without the title bar. Where Segoe UI isn't installed, the letters look different.

After changing a drawing in `assets`, run `python3 tools/make-icons.py`.

## What each kind of test can't prove

| Kind | Can't prove |
| --- | --- |
| Small packages made for the tests | that Apple's real ones look the same |
| Real packages, image files, Apple's tools | that a Mac starts from the drive |
| The make-believe Windows | that the real one gives the same answers |
| Pictures of the window from the tests | that it looks like this in Windows, or that Windows's own dialogs and questions fit in |
| Wine | anything about disks, see below |
| A virtual PC with virtual sticks | what real sticks, ports and card readers do, how fast it is, or that Windows 10 and Intel or AMD processors behave the same |
| A drive that passes MacBoot's own check | that a Mac starts from it |
| One Mac starting from one drive | that other models do |

## With Apple's real installers

`tools/MacBoot.Lab` is a tool for developers. It writes image files only and has no code that opens a disk for writing.

```bash
dotnet run --project tools/MacBoot.Lab -- identify InstallAssistant.pkg
```

```bash
dotnet run -c Release --project tools/MacBoot.Lab -- image InstallAssistant.pkg installer.img 16000000000
```

The second command does everything that MacBoot does with a drive, and then checks the result. On a Mac, there are two more checks, and neither uses any code of MacBoot. The first asks Apple's own tools whether the image is in order. The second compares every file on it with the package:

```bash
tools/check-image.sh installer.img
```

```bash
python3 -I tools/compare-image.py installer.img InstallAssistant.pkg
```

Never put a package or an image into the repository.

### Results so far

| Date | What | Result |
| --- | --- | --- |
| 30 December 2026 | `identify` on 11.7.11, 12.7.6, 13.7.8, 14.8.10, 15.8.5, 26.7.5, 27.3.1 | version, build and app are right, Apple's signature is accepted |
| 30 December 2026 | the app of 11.7.11, 15.8.5 and 26.7.5, unpacked by MacBoot and by Python | same contents, byte for byte |
| 30 December 2026 | `startup` on the six Intel versions | every startup file matches Apple's signed manifest |
| 30 December 2026 | `partial` images of 11.7.11, 15.8.5 and 26.7.5, checked with `fsck_hfs`, `fsck_msdos`, `bless`, `codesign` on macOS 27.2.1 | all accepted |
| 30 December 2026 | `MacBoot.Storage.Tests` and `MacBoot.Installer.Tests` as Windows programs under Wine 11.23 | all pass, listing disks is skipped |
| 30 December 2026 | `image` with all of Monterey 12.7.4 (12.4 GB) for a drive of 62,026,416,128 bytes, as a Windows program under Wine 11.23 on an M1 Pro | finished in 3 min 54 s: 53 s to check the package, 122 s to write, 57 s to read back. It never used more than 192 MB of memory |
| 30 December 2026 | that image with `check-image.sh` and `compare-image.py` on macOS 27.2.1 | accepted; every file is the same as in Apple's package |
| 30 December 2026 | the same package with one bit changed in the middle or near the end, 1 MB cut off, 4 KB added, or one bit changed in its last 512 bytes | refused every time, before any drive was opened |
| 30 December 2026 | that package with a drive of 14,000,000,000 bytes | refused, nothing written |
| 30 December 2026 | `verify` on that image with one bit changed | found |
| 30 December 2026 | all of Monterey 12.7.4 onto virtual sticks, by Windows 11 | [see below](#what-was-tried) |
| 30 December 2026 | the same with the window, by mouse and by keyboard | [see below](#with-the-window) |
| 31 December 2026 | `identify` on the same seven, after the engine had been rebuilt to go by contents instead of versions | the same as before |
| 31 December 2026 | `partial` image of 27.3.1 with `check-image.sh` on macOS 27.2.1 | accepted, and the app is the same as the one that Apple's `cpio` unpacks |
| 31 December 2026 | `image` with all of Golden Gate 27.3.1 (18.0 GB), on an M1 Pro, for a drive of 62,026,416,128 bytes | finished in 36 s on the Mac's own disk; accepted by `check-image.sh`, and with `compare-image.py`, every file is the same as in Apple's package |
| 31 December 2026 | the same with Monterey 12.7.4, to see that nothing has changed for Intel Macs | finished in 40 s, with the same result |
| 31 December 2026 | all of Golden Gate 27.3.1 onto three virtual sticks, with the window, by Windows 11 | [see below](#with-the-window) |
| 31 December 2026 | macOS 27 onto a real USB stick, with MacBoot 0.2.0 on an old Windows laptop, then a MacBook Air (M1) started from it | the installer opened and installed macOS 27 onto a new partition, which works. Reported by the project's owner |
| 31 December 2026 | `catalog` with Apple's servers, on an M1 Pro | 31 installers, from 11.7.10 to 27.3.1, in 4.8 s |
| 31 December 2026 | `download` of 27.3.1 from Apple's servers, starting from a copy with 25 damaged pieces and the end cut off, stopped after 25 s and continued | kept the 1689 good pieces of 1718, got the others, and the result is the same as the original |
| 31 December 2026 | `window-test.ps1` on GitHub's Windows (build 26100, x64) with Apple's servers | 31 installers in the list; 1.8 GB of Ventura 13.7.8 at up to 267 MB per second, with a pause after 161 of 1164 pieces, from where it went on |
| 31 December 2026 | all of Golden Gate 27.3.1 onto a virtual stick, with the window of 0.3.0, by Windows 11 | accepted by `check-image.sh`, and with `compare-image.py`, everything is the same as in Apple's package |
| | a complete download from zero | **not done yet** |
| | an Intel Mac, macOS 11 to 26 on any Mac, Windows 10 for certain | **not done yet** |

## On Windows

`MacBoot.Storage.Tests` and `MacBoot.Installer.Tests` have a few tests that only run on Windows. They ask about disks but never open one for writing, and use ordinary files for reading and writing.

One test starts a second process with administrator rights. It skips itself unless the tests already have them, because Windows would ask. To see that question, run it like this from a normal account:

```powershell
$env:MACBOOT_TEST_ELEVATION = "1"; dotnet test tests/MacBoot.Installer.Tests
```

This shows what MacBoot thinks of every drive in the PC, and changes nothing:

```bash
dotnet run --project tools/MacBoot.Lab -- drives
```

**Do this first on every new kind of Windows PC, from a normal account and without administrator rights.** If it says that the disks in use couldn't be found out, MacBoot's window would never offer a drive on that PC, and nothing else is worth testing before that's solved. The automatic tests can't show this, because on GitHub they run with administrator rights. It worked on Windows 11.

`.github/workflows/ci.yml` runs all tests on a real Windows for every change. On Linux it doesn't check whether the texts in the window fit, because Segoe UI is missing there. `release.yml` runs them again before it publishes a version.

### Wine

Wine can run the tests on a Mac or Linux PC. It's good for catching mistakes in calls to Windows, and not for anything about disks.

```bash
dotnet publish tests/MacBoot.Storage.Tests -r win-x64 --self-contained -o artifacts/storage-tests
```

```bash
wine artifacts/storage-tests/MacBoot.Storage.Tests.exe
```

On a Mac with Apple silicon, about every fifth run of `MacBoot.Installer.Tests` freezes under Wine while it starts the second process: .NET tries to pause all threads and never succeeds. Set these three before starting Wine. They make .NET pause less often, and eight runs in a row went through:

```bash
export DOTNET_TieredCompilation=0 DOTNET_gcConcurrent=0 DOTNET_GCgen0size=0x20000000
```

**Wine gives Windows programs access to the drives of the computer it runs on.** Never run anything under Wine that opens a drive for writing.

| Works under Wine 11.23 | Doesn't |
| --- | --- |
| Reading and writing whole sectors past 4 GB, in a file | Listing disks: Device Manager error 46, "no such registry key" |
| Error codes, paths, the volume of a file | Finding out which disk the PC started from |
| Starting and stopping to watch for drives | Asking for administrator rights: Wine doesn't ask |
| Starting the second process, the pipe with its rights, request and answer | Refusing a program without administrator rights: under Wine, every program has them |

What Wine can't show, a virtual Windows PC can.

## The download, with the real window

`tools/window-test.ps1` starts MacBoot on Windows and operates its window the way a screen reader does. It opens Apple's list, downloads a part of an installer, pauses, goes on and goes back. With `-Complete`, it downloads the whole installer. It never chooses a drive. GitHub runs it for changes to the downloader.

```powershell
powershell -File tools/window-test.ps1 artifacts/win-x64/MacBoot.exe artifacts/pictures
```

## In a virtual Windows PC

A virtual PC can have a USB stick plugged in that's really a file. That makes it the one place where a test may erase a drive without asking anybody, and where a stick can be pulled out or swapped at an exact moment.

`tools/MacBoot.VirtualStick` does everything that MacBoot's window does with a drive, but without a window, so that a script can use it: it takes hold of a stick, has the second process erase and fill it, follows its reports, and ejects the stick. Because nobody confirms the drive, it only accepts the virtual sticks of [QEMU](https://www.qemu.org). A rule test makes sure of that.

```bash
dotnet publish tools/MacBoot.VirtualStick -c Release -r win-x64 --self-contained -o artifacts/virtual-stick
```

```powershell
MacBoot.VirtualStick.exe write InstallAssistant.pkg <serial number of the stick>
```

In QEMU, a stick is an image file with `-device usb-storage,removable=on,serial=...`. While the PC runs, QEMU's monitor adds one with `device_add`, pulls it out with `device_del`, and swaps the card in a virtual card reader (`usb-bot` with `scsi-hd,removable=on`) with `blockdev-remove-medium` and `blockdev-insert-medium`. Never give QEMU a real disk or USB device.

On a Mac with Apple silicon, Windows 11 for Arm runs at full speed and runs MacBoot's x64 version. QEMU 11.2 needs `-M virt,gic-version=2 -accel hvf,kernel-irqchip=off` there: with its own defaults, Windows Setup was about ten times slower.

### What was tried

On 30 December 2026, in Windows 11 Pro 26H2 for Arm, build 26300.9457, with MacBoot's x64 version and the complete installer of Monterey 12.7.4. The runs with Golden Gate 27.3.1 are from the day after, with MacBoot 0.2.0. All sticks were virtual.

#### With the window

The sticks had 32 GB, and the screen 1024 × 768 or 800 × 600 pixels.

| What was done | Result |
| --- | --- |
| a whole drive with the mouse, from choosing the stick to ejecting it | finished in 2 to 3 minutes; every file is the same as in Apple's package |
| the same with the keyboard alone | the same; whatever had the focus could be seen, on every page and in every question |
| a whole drive with Golden Gate 27.3.1 (18.0 GB), on sticks of 62 GB, 32 GB and 31 GB. The last one had exactly the size of a Kingston DataTraveler 3.0, with an odd number of sectors (60,538,881) | finished in 2 minutes each; accepted by `check-image.sh`, and every file is the same as in Apple's package. The window says "For Macs with Apple silicon, not for Intel Macs" |
| from a normal account | works up to the point where Windows asks for an administrator's name and password. What follows was only tried [without the window](#without-the-window) |
| "No" to Windows's question | "Windows didn't allow MacBoot to write to the USB drive.", "Nothing was erased."; after "Back", the stick and the installer are still chosen |
| the window closed while MacBoot writes | it asks first. After "Stop", it's gone within a second, and the stick doesn't look like a finished one |
| cancelled during the check | stops without asking, nothing erased |
| the stick unplugged during the question, during the check, and while writing | "The USB drive was disconnected." within a second. The question closes by itself, and the stick has to be chosen again |
| a card put into a card reader while MacBoot is open | it's there as soon as the list is opened |
| a stick of 8 GB | "The USB drive is too small.", and the button stays off |
| a text file, and the first 300 MB of an installer, dropped on the window | "This file isn't an installer package.", "This installer is incomplete." |
| light and dark, 100%, 125% and 200%, also changed while MacBoot is open | it follows at once. Where the screen is too small, the text scrolls and the buttons stay visible |
| what a screen reader gets to know, listed with Windows's UI Automation | every control has a name; the whole question is announced, and each step once. Nobody has listened to it with a real screen reader yet |
| ejected | "You can unplug the USB drive now." |
| started from inside a ZIP file, or without its libraries | a message says to extract all files first |

#### Without the window

These runs used `MacBoot.VirtualStick`, mostly with sticks of 62,026,416,128 bytes. `MacBoot.Storage.Tests` and `MacBoot.Installer.Tests` passed there too, with none skipped.

| Making a drive | Result |
| --- | --- |
| from an administrator's account, with Windows's question | finished in 1 min 56 s; every file is the same as in Apple's package, and `check-image.sh` accepts the drive |
| from a normal account, where Windows asks for an administrator's name and password | finished; every file is the same as in Apple's package |
| on a stick that MacBoot had already finished once | finished; every file is the same as in Apple's package, and `check-image.sh` accepts the drive |
| on a stick of 32,015,679,488 bytes with sectors of 4096 bytes | finished. A Mac only opens such an image with a partition table for sectors of 512 bytes, so a copy got one. In that copy, every file is the same as in Apple's package, and `check-image.sh` accepts it |

| Which drives it offers | Result |
| --- | --- |
| without administrator rights, from both accounts | it finds out everything it needs |
| the PC's own disks, a USB hard drive | refused, before Windows asks for permission |
| the stick that holds the installer, or the one MacBoot was started from | refused, before Windows asks for permission |
| an empty card reader, a DVD drive | don't get in the way |
| a stick with NTFS whose contents the account may not open | shown with its name, and accepted |
| an empty stick; one with NTFS, exFAT or FAT32, with either kind of partition table or with none; one with two partitions | accepted, and MacBoot can lock everything on them |

| Where the installer is | What MacBoot did |
| --- | --- |
| behind a link in a folder whose path has 391 letters of several alphabets | read it |
| on a network drive, with a letter that doesn't exist for the process with administrator rights | read it |
| moved or deleted, or its drive or server isn't there | "The installer file can't be read.", before Windows asks for permission |
| on a USB hard drive that's pulled out while MacBoot writes | "The installer file can't be read." |

| What keeps a drive from being erased | What MacBoot did |
| --- | --- |
| a write-protection switch; Windows's setting that keeps all USB drives read-only; a company's rule that only drives with BitLocker may be written; a partition marked as read-only | "The USB drive is write-protected.", before Windows asks for permission |
| a company's rule against writing to any removable disk | "Windows stopped MacBoot from writing to the USB drive.", before the installer is checked |
| BitLocker To Go, locked or unlocked | "The USB drive is encrypted.", before the installer is checked. File Explorer formats such a drive in a few seconds, even without its password |
| a file on it open in another program | "Another program is using the USB drive.", before the installer is checked. An Explorer window that shows the drive doesn't matter |
| too small (4 GB) | "The USB drive is too small.", before the installer is checked |
| controlled folder access | "Windows stopped MacBoot from writing to the USB drive.", at the first write |

Nothing was erased in any of these cases.

| What happened to the drive | What MacBoot did |
| --- | --- |
| swapped for another one with the same name, serial number and size while Windows asked for permission, and in another run during the check | "This isn't the drive you confirmed." The second stick stayed untouched |
| card swapped in a card reader during the check, and in another run while writing | stopped; the second card was exactly as before |
| card swapped within a second before MacBoot was started, so that Windows still gave the name of the card before | MacBoot showed the name of the card in the reader. Before it learned to do that, it showed the wrong name, but refused to erase the card: "This isn't the drive you confirmed." |
| unplugged during the check, while writing, and while reading back | "The USB drive was disconnected." |
| cut off from its power because somebody had the PC hibernate while MacBoot wrote | after the PC woke up: "The USB drive was disconnected." |
| ejected in Windows while MacBoot wrote | Windows refused |
| worn out, so that one place can't be written any more | "Writing to the USB drive failed." |
| worn out, so that one place can't be read back; in another run, one wrong bit among 13.6 GB | "The USB drive doesn't contain what MacBoot wrote to it." |

| What happened to MacBoot | Result |
| --- | --- |
| "No" to Windows's question | says so, nothing erased |
| nobody answers Windows's question | Windows closes it after two minutes, and MacBoot says the same as after "No" |
| cancelled while Windows asked, then answered with "Yes"; in other runs, cancelled within seconds after "Yes" | both processes ended at once, nothing erased. Before this was fixed, they waited for each other forever |
| cancelled while writing | stopped within half a second |
| the window killed while the worker wrote | the worker stopped, nothing more was written |
| the worker killed while it wrote | the window said that the drive isn't finished |
| started a second time for the same stick while the first one wrote | the second one: "Windows stopped MacBoot from writing to the USB drive."; the first one finished, and every file is the same as in Apple's package |

After every run that stopped while writing, the first and the last MiB of the drive were empty, so nothing takes it for a finished one.

## Testing on a real USB drive

Everything on the drive is lost. Use one that holds nothing you need, and unplug all others first.

Except for numbers 7 and 9, all of this has worked in a virtual PC with Windows 11. Number 1 has also worked with a real stick on an ordinary laptop. The others haven't been tried there. Real drives and card readers may behave differently, and so may Windows 10.

1. Make a drive with MacBoot. Note the version of Windows, the drive's model and size, how long it took, and the log.
2. Unplug it, plug it in again, and compare it with the package once more.
3. Unplug a drive in the middle of writing. MacBoot has to say so in plain words, and must not say that the drive is finished.
4. Open a file on the drive in another program and try to erase it. MacBoot has to refuse.
5. With a card reader and two cards of the same size: swap the cards while MacBoot checks the installer, and in another run while it writes. MacBoot has to stop, and the second card has to be untouched. Then swap two cards with different names as fast as you can, and only choose the drive after that. MacBoot has to show the name of the second card.
6. With two sticks of the same model: swap them while Windows asks for permission, and in another run while MacBoot checks the installer. MacBoot has to say that this isn't the drive that was confirmed.
7. Let MacBoot check an installer for several minutes with a stick that Windows puts to sleep in the meantime. If MacBoot then says that the drive was swapped, that's a false alarm, and it has to be fixed.
8. Try a stick that's protected with BitLocker To Go, once locked and once unlocked. MacBoot has to refuse both before it checks the installer. Then format the stick in File Explorer, as the message says, and try again.
9. On a laptop on battery, start writing and don't touch it for longer than the time after which it goes to sleep. Whatever happens, MacBoot must not say that the drive is finished when it isn't.
10. Try it on a PC with an empty card reader and an empty DVD drive. MacBoot mustn't refuse to work because of them.
11. Plug a finished drive into Windows again. If Windows offers to format it, MacBoot's last screen has to warn about that.

## Testing on a real Mac

1. Note the exact model, and its processor or chip: Apple menu, About This Mac. MacBoot's window says which Macs an installer is for.
2. If it's an Intel Mac with a [T2 chip](https://support.apple.com/103265), allow starting from external media in [Startup Security Utility](https://support.apple.com/102522).
3. Shut the Mac down and plug the drive into the Mac itself.
4. On a Mac with Apple silicon, press the power button and hold it until the startup options appear. On an Intel Mac, turn it on and hold the Option (⌥) key.
5. Does the drive appear, with the right name and icon? Take a photo. On a Mac with Apple silicon, the list changes while you look at it, so it's worth trying another port.
6. Choose it. Does the installer's window open? Take a photo.
7. Only go on with a Mac that may be erased: does macOS install completely? The Mac needs the internet for that.
8. Add a line to the [hardware log](COMPATIBILITY.md#hardware-log), also when it failed. If an Intel Mac stops early, hold Command-V while starting and photograph the last lines of text.
