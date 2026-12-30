# What MacBoot writes to a drive

This describes the layout and every detail that isn't obvious from the formats' own documentation. The code is in `src/MacBoot.Filesystems` and `src/MacBoot.Installer/DriveLayout.cs`.

## The whole drive

| Where | What |
| --- | --- |
| sector 0 | protective MBR |
| sector 1 onwards | GUID partition table |
| 1 MiB | EFI system partition, FAT32, empty: 200 MiB, or 300 MiB on drives with 4096-byte sectors |
| after that, up to the last whole MiB | HFS+ partition with the installer |
| last sectors | second copy of the partition table |

The EFI system partition is there because Apple's Disk Utility makes one on every drive it prepares. Nothing has shown that a Mac needs it to start. FAT32 needs at least 65,525 clusters and a cluster can't be smaller than a sector, which is why it's larger on drives with large sectors.

### The order of writing

Until the last step, nothing on the drive looks finished, to Windows or to a Mac:

1. Clear the last MiB, then the first. The end goes first because Rufus notes that Windows sometimes refuses to have it overwritten. If that happens, the drive's old contents still work. Windows 11 allowed it every time so far.
2. The FAT32 volume.
3. The HFS+ volume: files one after another, then the indexes, then the volume header at both ends.
4. The partition table: second copy, first copy, and the protective MBR last.

Then everything is read back, starting from the partition table, the way a Mac would find it.

## GUID partition table

As in chapter 5 of the UEFI specification. The HFS+ partition has Apple's type `48465300-0000-11AA-AA11-00306543ECAC`. Macs skip an HFS+ volume with any other type. Windows only gives letters to partitions of [its own type](https://learn.microsoft.com/windows/win32/api/winioctl/ns-winioctl-partition_information_gpt). So on Windows 11, Explorer doesn't show the finished drive at all, Windows doesn't offer to format it, and it leaves every sector as it is.

## HFS+

The format is documented in [TN1150](https://developer.apple.com/library/archive/technotes/tn/tn1150.html). MacBoot writes a new volume in one go and never changes an existing one.

| Detail | Value | Reason |
| --- | --- | --- |
| Block size | 4096 bytes | the default of Apple's formatter, `newfs_hfs` |
| Files | each in one piece, in the order of the package | fastest for a flash drive; the list of fragments stays empty |
| Journal | none | the volume is written once, and Macs start without one |
| Index nodes | 8192 bytes (files, attributes) and 4096 bytes (fragments) | `fsck_hfs` accepts them. On a volume of 400 MB, Apple's formatter chose 4096 bytes for files and the same two sizes for the others. |
| Attributes index | there, but empty | Apple's formatter always creates it, and DiscUtils refuses a volume without it |
| Unused space in a file's last block | zeros | nothing from the drive's earlier contents ends up inside a file |
| Case | names ignore it, as on every Mac by default | |

### What makes the volume bootable

That's different for the two kinds of Macs.

**Apple silicon:** nothing in the volume itself. The partition has to have the type "Apple HFS+", and the file `.IAPhysicalMedia` has to be there. [FEASIBILITY.md](FEASIBILITY.md#on-every-drive) has the details. When the package has nothing for Intel Macs, as with macOS 27, the numbers below stay zero, except for the volume ID. SlickStick found all eight to be zero on a drive made by Apple's own tool.

**Intel:** two of the eight "Finder info" numbers in the volume header: number 0 is the folder `/System/Library/CoreServices`, number 1 the file `boot.efi` in it. That's what `bless` sets on a Mac. Number 5 is set to the same folder, and 6 and 7 are a random volume ID. `bless --info` on a Mac reads them back correctly.

The volume's own icon is the file `.VolumeIcon.icns` together with the "custom icon" flag (`0x0400`) on the root folder.

### The order of names

HFS+ keeps names sorted, ignoring case, and a Mac finds a file by searching in that order. One name in the wrong place, and a Mac doesn't find the file. TN1150 describes the method, but the table that says which characters count as equal isn't in it. Apple's source code has the table, under a licence that doesn't fit the GPL, so it was measured instead, on 29 December 2026 with macOS 27.2.1:

1. Create an empty HFS+ volume with Apple's tools.
2. Create a file named `x?z` for every 16-bit character `?` except `/` and the surrogates. If macOS says that the file exists already, the character counts as equal to an earlier one: 721 did.
3. Detach the volume and read its index as raw bytes. It holds the 62,766 remaining names in Apple's order, in the exact form macOS stored them.
4. For each of the 721, find out which earlier name it matched.

The result is 312 characters that count as another one, in 68 ranges, and 16 invisible characters that are skipped. Sorting all 62,766 names with these rules gives Apple's order without a single difference. The fixture `tests/MacBoot.Filesystems.Tests/Data/hfs-name-order.txt` holds a part of the measurement, and the tests compare with it.

### How names are stored

- Accented letters are split up: `é` is stored as `e` and an accent (canonical decomposition). macOS leaves U+2000 to U+2FFF and U+F900 to U+FAFF as they are, and does the same with Balinese (U+1B00 to U+1B7F), which is younger than the Unicode version it uses.
- `/` and `:` are swapped, because HFS+ uses `:` where macOS uses `/`.
- Not handled: macOS stores U+2400 in a special way and doesn't accept U+FFFE and U+FFFF. No name in any of Apple's seven installers has a character outside ASCII.

### Times

HFS+ counts seconds from 1904 to 2040 in UTC. All four times of a file are set to the time in the package.

## How it was checked

- `fsck_hfs -fn`, `fsck_msdos -n`, mounting on macOS, `bless --info` and `codesign --verify --deep --no-strict` accept image files with the real contents of 11.7.11, 15.8.5 and 26.7.5. Those images left out the recovery system and the copy of the package. They also accept a complete one for a 62 GB drive, made from 12.7.4. `tools/check-image.sh` runs these checks.
- `tools/compare-image.py` reads that complete image through macOS's own HFS+ driver. The contents of every file are the same as in Apple's package. In the app, so are the rights and the owner of every file, folder and link.
- `codesign` in its default, stricter mode refuses the app, and it refuses the same app unpacked with Apple's own `cpio` in the same way.
- [DiscUtils](https://github.com/LTRData/DiscUtils), written by other people, reads the volumes in MacBoot's automated tests.
