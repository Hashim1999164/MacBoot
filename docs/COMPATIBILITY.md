# Compatibility

| Status | Meaning |
| --- | --- |
| Supported | A drive made by MacBoot started a real Mac and opened the installer, and the result is in the hardware log below |
| Experimental | Everything is implemented, but no Mac has started from it yet |
| Unsupported | There is no reliable implementation |
| Unknown | MacBoot doesn't recognise the package |

**Nothing is Supported yet. No drive made by MacBoot has been started on a Mac.**

## Intel Macs

| macOS | Checked with | Status | Smallest drive | Notes |
| --- | --- | --- | --- | --- |
| High Sierra 10.13, Mojave 10.14, Catalina 10.15 | | Unsupported | | Apple offers these as about eleven loose files, not as one package |
| Big Sur 11 | 11.7.11 (20G1443) | Experimental | 16 GB | |
| Monterey 12 | 12.7.4 (21H1123), 12.7.6 (21H1320) | Experimental | 16 GB | the whole job was tested with 12.7.4, into an image file |
| Ventura 13 | 13.7.8 (22H730) | Experimental | 16 GB | |
| Sonoma 14 | 14.8.10 (23J643) | Experimental | 32 GB | |
| Sequoia 15 | 15.8.5 (24H350) | Experimental | 32 GB | |
| Tahoe 26 | 26.7.5 (25G450) | Experimental | 32 GB | |
| Golden Gate 27 | 27.3.1 (26C91) | Unsupported | | Apple's installer has no startup files for Intel Macs |

For every version marked Experimental, the package named in the table was recognised, Apple's signature on it was checked, its app was unpacked, and its startup files were compared with Apple's signed boot manifest. For 11.7.11, 15.8.5 and 26.7.5, Apple's own tools also checked an image with everything except the recovery system and the copy of the package. For 12.7.4, MacBoot did the whole job in Windows 11, onto a virtual USB stick, and every file on it is the same as in Apple's package.

Two things a drive can't change:

- Whether a Mac can run a certain version of macOS. Apple's installer decides that.
- Whether a Mac may start from USB. Models with a [T2 chip](https://support.apple.com/103265) refuse it until starting from external media is allowed in [Startup Security Utility](https://support.apple.com/102522).

## Macs with Apple silicon

Unsupported. They start in a different way, which is a separate milestone.

## Windows

MacBoot is made for Windows 10 and 11, 64-bit. It works in Windows 11 26H2 in a virtual PC, with virtual USB sticks, from choosing the drive in the window to ejecting it: [what was tried](TESTING.md#what-was-tried). **It hasn't run on Windows 10, on an ordinary PC, or with a real USB drive yet.**

## Hardware log

One line for every attempt, also the failed ones. [TESTING.md](TESTING.md#testing-on-a-real-mac) explains how to test.

| Date | Mac model | Chip | macOS on the drive | USB drive | MacBoot version | Drive appears | Installer opens | macOS installed | Tested by |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| | | | | | | | | | |
