# Feasibility report

Written 30 December 2026. This report answers the first task in [SPEC.md](SPEC.md): can a Windows program turn Apple's macOS installer into a bootable USB drive, without another Mac?

## The answer

**Yes for macOS 11 to 26 on Intel Macs, with one question left that only hardware can answer: does a Mac start from the finished drive?**

Every step has been built, and none needs Apple's tools, a second Mac, a driver or paid software. Each step that could be tried without a Mac's firmware has been tried with Apple's real files, and the whole job in Windows 11 with a virtual USB stick, as the table shows. Nothing has been booted yet, so no macOS version is called Supported. [COMPATIBILITY.md](COMPATIBILITY.md) keeps that list.

| Step | Built | What it was tested on | What is still missing |
| --- | --- | --- | --- |
| Tell a macOS installer from any other file, read its version and build | yes | all seven current installers, 11.7.11 to 27.3.1 | |
| Check that Apple signed the package | yes | the same seven | |
| Check the whole package against Apple's checksums | yes | all 12.4 GB of Monterey 12.7.4; copies of it with one changed bit, cut short, or with something added are refused | the larger versions |
| Unpack the installer app | yes | the real app of all seven; for three of them, Python unpacks the same bytes and Apple's `codesign` accepts the result | |
| Pick the right startup files | yes | six Intel versions; every file matches Apple's signed boot manifest | |
| Unpack the recovery system | yes | the complete one of Monterey 12.7.4: it matches Apple's 107 checksums, and `hdiutil` accepts it; of the others, the start and the end | the other versions |
| Write the partition table, FAT32 and HFS+ | yes | a virtual USB stick of 62 GB with all of Monterey 12.7.4, written by Windows 11; `fsck_hfs`, `fsck_msdos`, `bless` and macOS itself accept it, and every file is the same as in Apple's package | a real drive |
| Read the finished drive back and compare it | yes | the same stick; a single changed bit is found | a real drive |
| Find USB drives and refuse the wrong ones | yes | Windows 11 with virtual sticks, card readers and hard drives, also swapped, unplugged, encrypted and faulty ones; a make-believe Windows for what can't be staged there | real drives and card readers, Windows 10 |
| Write to a USB drive on Windows | yes | Windows 11 with virtual sticks | a real drive, Windows 10 |
| Run the disk work in a second process with administrator rights | yes | Windows 11, from an administrator's account and from a normal one | |
| Do all of this from a window | yes | Windows 11, with the mouse and with the keyboard alone | a PC that isn't virtual, a real screen reader |
| Start a Mac from the drive, open the installer, install macOS | | **not tested** | an Intel Mac |

If the layout below turns out not to start a Mac, there is a second one that other people report booting on real Macs. See [SlickStick](#existing-projects-worth-studying).

## How an installer drive works

Apple's own tool, `createinstallmedia`, only runs on macOS, and Apple doesn't document what it produces. The layout here was put together from several independent sources, listed at the end, and it wasn't compared with an Apple-made drive.

What happens on an Intel Mac:

1. The firmware finds the HFS+ volume and runs the program its header points at, `boot.efi`.
2. `boot.efi` reads `com.apple.Boot.plist`, loads the kernel, and tells it to use `BaseSystem.dmg` as its disk. The kernel checks that image against `BaseSystem.chunklist`, which Apple signed.
3. The recovery system in that image starts, finds the file `.IAPhysicalMedia`, and opens the installer app that it names.
4. The app installs macOS from `SharedSupport.dmg` inside itself. That file is the whole package from Apple, byte for byte. This is why a drive needs so much space.

| Path on the drive | Where it comes from in Apple's package |
| --- | --- |
| `/Install macOS ….app/` | the package's `Payload` |
| `…/Contents/SharedSupport/SharedSupport.dmg` | the complete `.pkg` file |
| `/System/Library/CoreServices/boot.efi` and `bootbase.efi` | `AssetData/boot/Firmware/System/Library/CoreServices/bootbase.efi` |
| `/System/Library/KernelCollections/BootKernelExtensions.kc` | `AssetData/boot/System/Library/KernelCollections/BootKernelExtensions.kc` |
| `/Firmware/BaseSystem.dmg.x86.trustcache` | `AssetData/boot/Firmware/BaseSystem.dmg.x86.trustcache` |
| these four files with `.<model>.im4m` added | `AssetData/boot/Firmware/Manifests/InstallerBoot/…` |
| `/System/Library/CoreServices/SystemVersion.plist` and `PlatformSupport.plist` | `AssetData/boot/` |
| `/BaseSystem/BaseSystem.dmg` | macOS 11: `AssetData/Restore/BaseSystem.dmg`; from 12: unpacked from `AssetData/payloadv2/basesystem_patches/x86_64BaseSystem.dmg` |
| `/BaseSystem/BaseSystem.chunklist` | `AssetData/Restore/BaseSystem.chunklist` |
| `/Library/Preferences/SystemConfiguration/com.apple.Boot.plist` | written by MacBoot: `root-dmg=file:///BaseSystem/BaseSystem.dmg` |
| `/.IAPhysicalMedia` | written by MacBoot: the app's name, version and build |
| `/.VolumeIcon.icns` | the app's own icon |

The strongest evidence for this layout comes from Apple: the package holds a set of signed boot manifests named `InstallerBoot`, whose folder tree has the same paths as the drive. MacBoot compares the startup files with them before it erases anything.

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

## Filesystem requirements

The drive needs a GUID partition table, a small FAT32 partition as Apple's Disk Utility makes on every drive, and an HFS+ volume. APFS isn't needed. Windows can't write HFS+, and no maintained open-source library for .NET was found that can, so MacBoot has its own writer. It creates a complete new volume from start to end, which is much simpler and safer than changing an existing one. A journal isn't needed to start from a volume. [FILESYSTEMS.md](FILESYSTEMS.md) has the details and their sources.

## Known limits

- **macOS 27** has no startup files for Intel Macs, so there's nothing MacBoot could put on a drive for them.
- **Macs with Apple silicon** start from USB drives in another way. SlickStick reports that they accept a drive with an HFS+ volume and `.IAPhysicalMedia`. That's a separate milestone, and MacBoot promises nothing for it.
- **Intel Macs with a T2 chip** ([most models from 2018 to 2020, and the iMac Pro](https://support.apple.com/103265)) refuse to start from any USB drive until that is allowed in [Startup Security Utility](https://support.apple.com/102522), which needs the Mac's existing recovery system. SlickStick also reports that installing offline can fail there when the T2 chip itself needs an update.
- **macOS 10.13 to 10.15** aren't supported yet.
- **Large USB hard drives and SSDs** aren't offered as targets, on purpose. Windows reports them as fixed disks, like the ones people keep their files on.
- **Drive size:** 16 GB is enough for macOS 11 to 13. macOS 14 needs a little more than 16 GB, so in practice 32 GB from there on.
- **What can't be known in advance:** whether a certain Mac can run a certain macOS version. That's up to Apple's installer.

## Proposed first version

One tested combination before anything else: **macOS Monterey 12.7.6 on an Intel Mac without a T2 chip**, for example a MacBook Pro or iMac from 2015 to 2017. Those Macs have no startup security in the way, the package is one of the smallest, and it fits on a 16 GB drive.

1. Choose an existing `.pkg` file, choose a USB drive, confirm, wait, eject.
2. Then the download from Apple, because the first step already works without it.
3. Then the other versions, one at a time, each called Supported only after it has started a real Mac.

## Existing projects worth studying

No code was copied from any of them.

| Project | Licence | What it's useful for |
| --- | --- | --- |
| [SlickStick](https://github.com/mjevange/slickstick) | MIT | Builds macOS installer drives on Linux. Its notes compare its result with an Apple-made drive and report boots and full installs on real Macs. Its Intel layout is different from MacBoot's: the contents of a recovery image become the volume itself. That's the fallback if MacBoot's layout doesn't start. |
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

MacBoot is under the **GPL, version 3 or later**. It keeps MacBoot free, as the specification asks: anyone may change and share it, but only as open source. It allows learning from Rufus. As long as nobody else has contributed, the owner can still choose another licence.

**One thing has to be settled before MacBoot is published.** Two parts inside the finished program have terms of their own, and it isn't clear that these fit the GPL:

- Some of the files of .NET for Windows are under Microsoft's [.NET Library License](https://github.com/dotnet/core/blob/main/license-information-windows.md) instead of the MIT licence.
- Skia's library for Windows contains Adobe's DNG SDK. Its licence makes demands on those who sell products with it, and it names the law of California. Debian has [discussed it](https://alioth-lists.debian.net/pipermail/pkg-kde-extras/2020-February/031527.html), and no final decision was found.

The authors of the GPL [describe the way out](https://www.gnu.org/licenses/gpl-faq.html#GPLIncompatibleLibs): MacBoot's own licence can permit combining it with these two. Only the owner can add that. Using MacBoot, building it and changing it isn't affected.

- **Apple's installers** stay under Apple's licence. MacBoot contains none of Apple's files, not even in its tests, and only reads what the user chose or downloaded from Apple.
- **Apple's published source code** is under the APSL, which doesn't fit the GPL. Facts such as the layout of a chunk list were read there. No code was copied.

## Testing strategy

In short: every format has tests with small files made for the purpose, a second independent program checks what MacBoot writes, the disk safety rules are tested against a make-believe Windows, and only a real Mac decides whether a drive works. [TESTING.md](TESTING.md) has the commands and says what each kind of test can't prove.

## Open questions

| Question | How it will be answered |
| --- | --- |
| Does an Intel Mac start from this layout? | boot test with macOS 12.7.6 |
| Does Windows count media changes when nobody changed anything, for example after a USB drive has slept? Then MacBoot stops without need. | a long check of an installer with a real drive. Virtual sticks never sleep |
| Does Windows ever refuse to overwrite the last sectors of a USB drive? Rufus notes that it sometimes does. Windows 11 never did so far. | more drives |
| Do antivirus programs other than Microsoft's get in the way? | reports from people who use them |
| Does everything work the same on Windows 10? | the same tests there |
| May the finished program contain the [two parts](#licence) whose terms may not fit the GPL? | a permission that the owner adds to MacBoot's licence, before MacBoot is published |

## Sources

- HFS+: [Apple Technical Note TN1150](https://developer.apple.com/library/archive/technotes/tn/tn1150.html)
- XZ: [The .xz file format](https://tukaani.org/xz/xz-file-format.txt)
- Chunk list: `bsd/kern/chunklist.h` in [Apple's XNU source](https://github.com/apple-oss-distributions/xnu)
- What's inside installer apps: [The Eclectic Light Company](https://eclecticlight.co/2021/09/20/inside-macos-installer-apps-and-disks/)
- `root-dmg` on finished drives: [big-sur-micropatcher](https://github.com/barrykn/big-sur-micropatcher) and [Clover](https://github.com/CloverHackyColor/CloverBootloader)
- Starting from external drives: [Apple Support: Startup Security Utility](https://support.apple.com/102522)
- Windows: the pages linked next to the code in `src/MacBoot.Storage`
- Everything about the packages themselves was read from the seven installers named in [COMPATIBILITY.md](COMPATIBILITY.md)
