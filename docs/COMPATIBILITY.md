# Compatibility

| Status | Meaning |
| --- | --- |
| Supported | A drive made by MacBoot started a real Mac and opened the installer, and the result is in the hardware log below |
| Experimental | Everything is implemented, but no Mac has started from it yet |
| Unsupported | There is no reliable implementation |
| Unknown | MacBoot doesn't recognise the package |

**macOS 27 is Supported on Macs with Apple silicon.** No Intel Mac and no other version of macOS has been tried yet.

## Versions of macOS

| macOS | Checked with | Intel Macs | Macs with Apple silicon | Smallest drive |
| --- | --- | --- | --- | --- |
| High Sierra 10.13, Mojave 10.14, Catalina 10.15 | | Unsupported | don't run there | |
| Big Sur 11 | 11.7.11 (20G1443) | Experimental | Experimental | 16 GB |
| Monterey 12 | 12.7.4 (21H1123), 12.7.6 (21H1320) | Experimental | Experimental | 16 GB |
| Ventura 13 | 13.7.8 (22H730) | Experimental | Experimental | 16 GB |
| Sonoma 14 | 14.8.10 (23J643) | Experimental | Experimental | 32 GB |
| Sequoia 15 | 15.8.5 (24H350) | Experimental | Experimental | 32 GB |
| Tahoe 26 | 26.7.5 (25G450) | Experimental | Experimental | 32 GB |
| Golden Gate 27 | 27.3.1 (26C91) | doesn't run there | **Supported** | 32 GB |

Apple offers the versions before macOS 11 as about eleven loose files instead of one package, and MacBoot can't use those yet.

For every version from macOS 11, the package named in the table was recognised, Apple's signature on it was checked, and its app was unpacked. Up to macOS 26, its startup files for Intel Macs were compared with Apple's signed boot manifest. For 11.7.11, 15.8.5, 26.7.5 and 27.3.1, Apple's own tools also checked an image with everything except the recovery system and the copy of the package. For 12.7.4 and 27.3.1, MacBoot made whole drives in Windows 11, and every file on them is the same as in Apple's package.

One drive serves both kinds of Macs, if the version of macOS does. MacBoot's window says which Macs an installer is for.

**A macOS newer than 27:** MacBoot goes by what's in the package and not by its number, so it takes a newer one too, as long as Apple signs and packs it like all others since macOS 11. The window then may say that this macOS is newer than MacBoot. Whether a Mac starts from such a drive is unknown until somebody has tried it. [More about this.](FEASIBILITY.md#a-macos-that-macboot-doesnt-know)

Three things a drive can't change:

- Whether a Mac can run a certain version of macOS. Apple's installer decides that.
- Whether an Intel Mac may start from USB. Models with a [T2 chip](https://support.apple.com/103265) refuse it until starting from external media is allowed in [Startup Security Utility](https://support.apple.com/102522).
- Whether a Mac with Apple silicon gets as far as its startup options. They're on its own disk, so [that has to work](https://eclecticlight.co/2025/02/21/how-external-bootable-disks-work-with-apple-silicon-macs/).

## Windows

MacBoot is made for Windows 10 and 11, 64-bit. It has made a drive on an ordinary laptop with a real USB stick, and in Windows 11 26H2 everything from choosing the drive to ejecting it was tried: [what was tried](TESTING.md#what-was-tried). The laptop's version of Windows wasn't noted, so nobody knows for certain yet that Windows 10 works.

## Hardware log

One line for every attempt, also the failed ones. [TESTING.md](TESTING.md#testing-on-a-real-mac) explains how to test.

| Date | Mac model | Chip | macOS on the drive | USB drive | MacBoot version | Drive appears | Installer opens | macOS installed | Tested by |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 31 December 2026 | MacBook Air | M1 | 27, build not noted | not noted | 0.2.0, on an old Windows laptop | yes | yes | yes, onto a new partition | the project's owner |
