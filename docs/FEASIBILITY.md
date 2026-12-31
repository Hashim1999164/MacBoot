# Feasibility report

Written 30 December 2026, and extended the day after with macOS 27 and Macs with Apple silicon. This report answers the first task in [SPEC.md](SPEC.md): can a Windows program turn Apple's macOS installer into a bootable USB drive, without another Mac?

## The answer

**Yes for macOS 11 to 27, with one question left that only hardware can answer: does a Mac start from the finished drive?**

MacBoot goes by what's inside a package and not by its version. So it also takes a macOS that's newer than MacBoot, [as far as anybody can know](#a-macos-that-macboot-doesnt-know).

Every step has been built, and none needs Apple's tools, a second Mac, a driver or paid software. Each step that could be tried without a Mac's firmware has been tried with Apple's real files, and the whole job in Windows 11 with a virtual USB stick, as the table shows. macOS 27 has started a Mac with Apple silicon and was installed from the drive, so it's called Supported. Nothing else has been booted yet. [COMPATIBILITY.md](COMPATIBILITY.md) keeps that list.

| Step | Built | What it was tested on | What is still missing |
| --- | --- | --- | --- |
| Tell a macOS installer from any other file, read its version and build | yes | all seven current installers, 11.7.11 to 27.3.1 | |
| Check that Apple signed the package | yes | the same seven | |
| Check the whole package against Apple's checksums | yes | all 12.4 GB of Monterey 12.7.4 and all 18.0 GB of Golden Gate 27.3.1; copies of the first one with one changed bit, cut short, or with something added are refused | the other versions |
| Unpack the installer app | yes | the real app of all seven; for four of them, another program unpacks the same bytes and Apple's `codesign` accepts the result | |
| Pick the right startup files for Intel Macs | yes | the six versions that have them; every file matches Apple's signed boot manifest | |
| Unpack the recovery system for Intel Macs | yes | the complete one of Monterey 12.7.4: it matches Apple's 107 checksums, and `hdiutil` accepts it; of the others, the start and the end | the other versions |
| Write the partition table, FAT32 and HFS+ | yes | virtual USB sticks with all of Monterey 12.7.4 and all of Golden Gate 27.3.1, written by Windows 11; `fsck_hfs`, `fsck_msdos`, `bless` and macOS itself accept it, and every file is the same as in Apple's package. A Mac has started from a real stick | |
| Read the finished drive back and compare it | yes | the same sticks, and a real one; a single changed bit is found | |
| Find USB drives and refuse the wrong ones | yes | Windows 11 with virtual sticks, card readers and hard drives, also swapped, unplugged, encrypted and faulty ones; a make-believe Windows for what can't be staged there | real drives and card readers, Windows 10 |
| Write to a USB drive on Windows | yes | Windows 11 with virtual sticks, and a real stick on an ordinary laptop | Windows 10 |
| Run the disk work in a second process with administrator rights | yes | Windows 11, from an administrator's account and from a normal one | |
| Do all of this from a window | yes | Windows 11, with the mouse and with the keyboard alone | a real screen reader |
| Start a Mac from the drive, open the installer, install macOS | yes | a MacBook Air with an M1 chip and macOS 27, from a drive made on an ordinary Windows laptop | an Intel Mac, and macOS 11 to 26 |

If the layout for Intel Macs turns out not to start one, there is a second one that other people report booting on real Macs. See [SlickStick](#existing-projects-worth-studying).

## How an installer drive works

Apple's own tool, `createinstallmedia`, only runs on macOS, and Apple doesn't document what it produces. The layout here was put together from several independent sources, listed at the end, and it wasn't compared with an Apple-made drive.

Every drive gets the same few things. What Intel Macs need on top of that is added when the package has it, and it does no harm to the others.

### On every drive

| Path on the drive | Where it comes from |
| --- | --- |
| `/Install macOS ….app/` | the package's `Payload` |
| `…/Contents/SharedSupport/SharedSupport.dmg` | the complete `.pkg` file, byte for byte |
| `/.IAPhysicalMedia` | written by MacBoot: the app's name, version and build |
| `/.VolumeIcon.icns` | the app's own icon. It's only the picture next to the drive's name |

The app installs macOS from `SharedSupport.dmg`. That it's the whole package isn't a guess: in all seven packages, a script of Apple's puts the package itself in that place after installing the app. It's also why a drive needs so much space.

For a Mac with Apple silicon, that's all:

1. It [always begins to start from its own disk](https://eclecticlight.co/2025/02/21/how-external-bootable-disks-work-with-apple-silicon-macs/). Holding the power button opens the startup options there.
2. They list a drive if it has a partition of the type "Apple HFS+", formatted as HFS+, and at its top the file `.IAPhysicalMedia` with three things in it: a version, a build, and the name of an app that's there.
3. When the user chooses it, the Mac takes the rest from that app. Nothing on the drive has to be marked for starting, as it is for Intel Macs.

Apple doesn't write about steps 2 and 3. They come from [SlickStick](https://github.com/mjevange/slickstick/blob/HEAD/docs/recognition-rules.md), whose author changed one thing at a time on a drive with macOS 27 and tried each on a real M1. Its drives without Apple's tool were listed and opened the installer. Whether macOS then installs completely wasn't tried there. No second source was found.

### For Intel Macs

An Intel Mac starts from the drive itself:

1. The firmware finds the HFS+ volume and runs the program its header points at, `boot.efi`.
2. `boot.efi` reads `com.apple.Boot.plist`, loads the kernel, and tells it to use `BaseSystem.dmg` as its disk. The kernel checks that image against `BaseSystem.chunklist`, which Apple signed.
3. The recovery system in that image starts, finds the file `.IAPhysicalMedia`, and opens the installer app that it names.

| Path on the drive | Where it comes from in Apple's package |
| --- | --- |
| `/System/Library/CoreServices/boot.efi` and `bootbase.efi` | `AssetData/boot/Firmware/System/Library/CoreServices/bootbase.efi` |
| `/System/Library/KernelCollections/BootKernelExtensions.kc` | `AssetData/boot/System/Library/KernelCollections/BootKernelExtensions.kc` |
| `/Firmware/BaseSystem.dmg.x86.trustcache` | `AssetData/boot/Firmware/BaseSystem.dmg.x86.trustcache` |
| these four files with `.<model>.im4m` added | `AssetData/boot/Firmware/Manifests/InstallerBoot/…` |
| `/System/Library/CoreServices/SystemVersion.plist` and `PlatformSupport.plist` | `AssetData/boot/` |
| `/BaseSystem/BaseSystem.dmg` | macOS 11: `AssetData/Restore/BaseSystem.dmg`; from 12: unpacked from `AssetData/payloadv2/basesystem_patches/x86_64BaseSystem.dmg` |
| `/BaseSystem/BaseSystem.chunklist` | `AssetData/Restore/BaseSystem.chunklist` |
| `/Library/Preferences/SystemConfiguration/com.apple.Boot.plist` | written by MacBoot: `root-dmg=file:///BaseSystem/BaseSystem.dmg` |

The strongest evidence for this layout comes from Apple: the package holds a set of signed boot manifests named `InstallerBoot`, whose folder tree has the same paths as the drive. MacBoot compares the startup files with them before it erases anything.

A package has either all of these files or not one of them. If only some are there, MacBoot refuses the package instead of making a drive that an Intel Mac can't use.

### What the seven packages have in common

| | macOS 11 to 26 | macOS 27 |
| --- | --- | --- |
| Description, app, and a disk image with an index and one archive | the same | the same |
| A script that puts the whole package in the place of `SharedSupport.dmg` | yes | yes |
| The build is in the package's own version: `26.2.91` is build 26C91 | yes | yes |
| Startup files for Macs with Apple silicon | yes | yes |
| Startup files for Intel Macs | yes | none |
| Intel models in the index | 61, 42, 26, 19, 17 and 7 | 0 |

macOS 27 is the first one that doesn't run on Intel Macs. Apart from that, nothing that MacBoot uses has changed since macOS 11.

### A macOS that MacBoot doesn't know

Apple brings out a new macOS every year. MacBoot is made so that this doesn't stop it:

- Name, build and size come from the package's own description, which Apple's signature covers. MacBoot holds no list of versions. The only thing it knows is which release was the newest when it was made.
- What's inside the disk image is only needed for two things: the exact version, and the files for Intel Macs. If a macOS newer than 27 is packed differently in there, MacBoot leaves that alone and makes the drive with the rest. The window then says that this macOS is newer than MacBoot. In a macOS up to 27, the same thing means that the file is damaged, and MacBoot refuses it.
- All of Apple's checksums are compared before anything is erased, whatever the version.

Three things would stop MacBoot. If Apple signs with another root certificate, or packs the app in a way that MacBoot can't open, it refuses the package before it erases anything. If Macs begin to look for something else on a drive, only a test on a Mac can show it.

## Package formats

| Format | Where it's used | Handled |
| --- | --- | --- |
| XAR, with Apple's signature | the `.pkg` file itself | yes |
| Disk image (UDIF) in the same file | one signed part of the `.pkg` is a complete image, and the last bytes of the file repeat its description, so one file is both things | yes |
| HFS+ | the volume inside that image | yes |
| ZIP64 | the archive with macOS in it, 11 to 17 GB | yes, with .NET's own reader |
| gzip or pbzx (XZ, LZMA2), then cpio | the installer app | yes |
| BXDIFF50 with pbzx inside | the recovery system from macOS 12 | yes, for complete images; Apple also uses the format for updates, which MacBoot refuses |
| IM4M | boot manifests | the checksums in it are read; Apple's signature on it isn't checked |
| Chunk list | checksums of the recovery system | yes |
| About eleven loose files instead of one package | macOS 10.13 to 10.15 | no, that needs a pipeline of its own |
| Packages for updates, apps, drivers | | recognised and refused |

What Apple's catalog offered on 29 December 2026: 10.13.5 to 10.15.7 as loose files; 11.7.10 and 11.7.11, 12.7.4 and 12.7.6, 13.7.8, 14.8.9 and 14.8.10, 15.7.9 to 15.8.5, 26.6.2 to 26.7.5 and 27.0 to 27.3.1 as single packages. The catalog and all packages are available over HTTPS.

How MacBoot reads it, found by looking at Apple's files on 31 December 2026:

- The catalog of macOS 27 has 658 products. 31 of them have an `InstallAssistant.pkg`, from 11.7.10 to 27.3.1. The older ones are about eleven loose files each, which MacBoot can't use yet.
- Name, version and build are in the product's English `.dist` file. It also lists the Macs: `supportedBoardIDs` for Intel, `supportedDeviceIDs` for Apple silicon.
- Each package has an `IntegrityDataURL`. The file there is a chunk list in the same format as the ones inside the package: a header of 36 bytes that starts with `CNKL`, then one entry of 36 bytes for each piece, with its size and its SHA-256. All 1718 pieces of the 27.3.1 package match.
- One connection to Apple's servers was as fast as sixteen on the line used for the test, 8 to 11 MB per second. MacBoot uses six, so that one slow connection doesn't hold up the others.

## Filesystem requirements

The drive needs a GUID partition table, a small FAT32 partition as Apple's Disk Utility makes on every drive, and an HFS+ volume. APFS isn't needed. Windows can't write HFS+, and no maintained open-source library for .NET was found that can, so MacBoot has its own writer. It creates a complete new volume from start to end, which is much simpler and safer than changing an existing one. A journal isn't needed to start from a volume. [FILESYSTEMS.md](FILESYSTEMS.md) has the details and their sources.

## Known limits

- **macOS 27** doesn't run on Intel Macs, so a drive with it is only for Macs with Apple silicon.
- **Macs with Apple silicon** [always begin on their own disk](https://eclecticlight.co/2025/02/21/how-external-bootable-disks-work-with-apple-silicon-macs/). If the system parts there are gone, no installer drive starts such a Mac, whoever made the drive.
- **Installing needs the internet**, also from a drive: the installer gets the firmware for the model [from Apple](https://support.apple.com/101578).
- **Intel Macs with a T2 chip** ([most models from 2018 to 2020, and the iMac Pro](https://support.apple.com/103265)) refuse to start from any USB drive until that is allowed in [Startup Security Utility](https://support.apple.com/102522), which needs the Mac's existing recovery system. SlickStick also reports that installing offline can fail there when the T2 chip itself needs an update.
- **macOS 10.13 to 10.15** aren't supported yet.
- **Large USB hard drives and SSDs** aren't offered as targets, on purpose. Windows reports them as fixed disks, like the ones people keep their files on.
- **Drive size:** 16 GB is enough for macOS 11 to 13. macOS 14 needs a little more than 16 GB, so in practice 32 GB from there on.
- **What can't be known in advance:** whether a certain Mac can run a certain macOS version. That's up to Apple's installer.

## Proposed first version

One tested combination for each kind of Mac before anything else:

- **macOS Monterey 12.7.6 on an Intel Mac without a T2 chip**, for example a MacBook Pro or iMac from 2015 to 2017. Those Macs have no startup security in the way, the package is one of the smallest, and it fits on a 16 GB drive.
- **macOS 27 on any Mac with Apple silicon.** Done on 31 December 2026, with a MacBook Air (M1).

And in this order:

1. Choose an existing `.pkg` file, choose a USB drive, confirm, wait, eject.
2. Then the download from Apple, because the first step already works without it. That's done since version 0.3.0.
3. Then the other versions, one at a time, each called Supported only after it has started a real Mac.

## Existing projects worth studying

No code was copied from any of them.

| Project | Licence | What it's useful for |
| --- | --- | --- |
| [SlickStick](https://github.com/mjevange/slickstick) | MIT | Builds macOS installer drives on Linux. Its notes compare its result with an Apple-made drive and report boots on real Macs of both kinds, and full installs on Intel Macs. For Macs with Apple silicon, its drives hold the same as MacBoot's. Its Intel layout is different: the contents of a recovery image become the volume itself. That's the fallback if MacBoot's layout doesn't start. |
| [Rufus](https://github.com/pbatard/rufus) | GPL-3.0 | How to write to USB drives on Windows without Windows getting in the way |
| [gibMacOS](https://github.com/corpnewt/gibMacOS) | MIT | Apple's catalogs |
| [macOS ISO Builder](https://github.com/LongQT-sea/macos-iso-builder) | GPL-3.0 | Which installers exist and how large they are |
| [big-sur-micropatcher](https://github.com/barrykn/big-sur-micropatcher) | none | Changes finished Apple-made drives, so it shows where things are on them |
| [Clover](https://github.com/CloverHackyColor/CloverBootloader) | BSD | Knows the paths and startup options of Apple's drives |
| [libdmg-hfsplus](https://github.com/planetbeing/libdmg-hfsplus) | GPL-3.0 | Disk images and HFS+ |
| [darling-dmg](https://github.com/darlinghq/darling-dmg) | GPL-3.0 | Reading disk images |
| [DiscUtils](https://github.com/LTRData/DiscUtils) | MIT | Reads HFS+ but can't write it. MacBoot's tests use it to check MacBoot's own writer. |
| [macUSB](https://github.com/Kruszoneq/macUSB), [TINU](https://github.com/ITzTravelInTime/TINU), [Mist](https://github.com/ninxsoft/Mist) | MIT, GPL-2.0, MIT | Run on a Mac and call Apple's tool, so they don't solve this problem |

No open-source program that builds a full macOS installer drive on Windows by itself was found.

## Dependencies

| Part | Choice | Why |
| --- | --- | --- |
| Runtime | .NET 10 LTS (MIT, [parts of it for Windows not](#licence)) | [supported until November 2028](https://dotnet.microsoft.com/platform/support/policy/dotnet-core); can be shipped inside the app |
| Window | Avalonia 12 (MIT) with Skia (BSD, [one part of it not](#licence)) and HarfBuzz (MIT) | draws its own controls, so it looks the same on Windows 10 and 11 |
| Icons | Lucide (ISC and MIT) | one style for everything |
| Calls to Windows | CsWin32 (MIT) | generates the declarations from Microsoft's own descriptions, so they can't be typed wrong |
| XAR, pbzx, cpio, disk images, HFS+ | MacBoot's own code | nothing maintained for .NET covers them with limits against hostile files |
| Tests | xUnit (Apache-2.0), DiscUtils (MIT) | an independent reader for what MacBoot writes |

[THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md) lists every package.

## Licence

MacBoot is under the **GPL, version 3 or later**. It keeps MacBoot free, as the specification asks: anyone may change and share it, but only as open source. It allows learning from Rufus.

Two parts inside the finished program have terms of their own, and it isn't clear that these fit the GPL:

- Some of the files of .NET for Windows are under Microsoft's [.NET Library License](https://github.com/dotnet/core/blob/main/license-information-windows.md) instead of the MIT licence.
- Skia's library for Windows contains Adobe's DNG SDK. Its licence makes demands on those who sell products with it, and it names the law of California. Debian has [discussed it](https://alioth-lists.debian.net/pipermail/pkg-kde-extras/2020-February/031527.html), and no final decision was found.

So the owner did what the authors of the GPL [recommend](https://www.gnu.org/licenses/gpl-faq.html#GPLIncompatibleLibs), and added an [additional permission](../ADDITIONAL-PERMISSION.md) for these two to MacBoot's licence, before it was published.

- **Apple's installers** stay under Apple's licence. MacBoot contains none of Apple's files, not even in its tests, and only reads what the user chose or downloaded from Apple.
- **Apple's published source code** is under the APSL, which doesn't fit the GPL. Facts such as the layout of a chunk list were read there. No code was copied.

## Testing strategy

In short: every format has tests with small files made for the purpose, a second independent program checks what MacBoot writes, the disk safety rules are tested against a make-believe Windows, and only a real Mac decides whether a drive works. [TESTING.md](TESTING.md) has the commands and says what each kind of test can't prove.

## Open questions

| Question | How it will be answered |
| --- | --- |
| Does an Intel Mac start from this layout? | boot test with macOS 12.7.6 |
| Does a Mac with Apple silicon list the drive, open the installer and install macOS? | boot test with macOS 27.3.1 |
| Does Windows count media changes when nobody changed anything, for example after a USB drive has slept? Then MacBoot stops without need. | a long check of an installer with a real drive. Virtual sticks never sleep |
| Does Windows ever refuse to overwrite the last sectors of a USB drive? Rufus notes that it sometimes does. Windows 11 never did so far. | more drives |
| Do antivirus programs other than Microsoft's get in the way? | reports from people who use them |
| Does everything work the same on Windows 10? | the same tests there |

## Sources

- HFS+: [Apple Technical Note TN1150](https://developer.apple.com/library/archive/technotes/tn/tn1150.html)
- XZ: [The .xz file format](https://tukaani.org/xz/xz-file-format.txt)
- Chunk list: `bsd/kern/chunklist.h` in [Apple's XNU source](https://github.com/apple-oss-distributions/xnu)
- What's inside installer apps: [The Eclectic Light Company](https://eclecticlight.co/2021/09/20/inside-macos-installer-apps-and-disks/)
- `root-dmg` on finished drives: [big-sur-micropatcher](https://github.com/barrykn/big-sur-micropatcher) and [Clover](https://github.com/CloverHackyColor/CloverBootloader)
- What a Mac with Apple silicon looks for on a drive: [SlickStick's tests on an M1](https://github.com/mjevange/slickstick/blob/HEAD/docs/recognition-rules.md)
- How such a Mac starts: The Eclectic Light Company, [in general](https://eclecticlight.co/2025/02/21/how-external-bootable-disks-work-with-apple-silicon-macs/) and [with macOS 27](https://eclecticlight.co/2026/09/29/create-an-external-boot-disk-in-golden-gate/)
- Starting from external drives: Apple Support, [Create a bootable installer for macOS](https://support.apple.com/101578) and [Startup Security Utility](https://support.apple.com/102522)
- Windows: the pages linked next to the code in `src/MacBoot.Storage`
- Everything about the packages themselves was read from the seven installers named in [COMPATIBILITY.md](COMPATIBILITY.md)
