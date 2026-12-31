# Troubleshooting

If nothing here helps, [ask](https://github.com/Hashim1999164/MacBoot/discussions) or [report a mistake](https://github.com/Hashim1999164/MacBoot/issues/new?template=bug.yml). Please attach the log: click "View Logs" on the last page, or the small list at the top right of the window. The logs are in `%LOCALAPPDATA%\MacBoot\logs`. They contain no serial numbers and no folder names.

## Starting MacBoot

### "Windows protected your PC"

Windows says that about every program that isn't signed with a certificate and that few people have downloaded yet. MacBoot isn't signed so far. If you got it from its [releases](https://github.com/Hashim1999164/MacBoot/releases), choose "More info", then "Run anyway".

### Is my download the real one?

This shows the checksum of the file. Compare it with the one in `SHA256SUMS.txt` on the page of the release:

```powershell
Get-FileHash .\MacBoot-0.3.0-win-x64.zip
```

A checksum on the same page only shows that nothing went wrong on the way. GitHub also signs a statement about which source code the file was built from. With [GitHub's command line tool](https://cli.github.com), you can check that:

```powershell
gh attestation verify MacBoot-0.3.0-win-x64.zip --repo Hashim1999164/MacBoot
```

### "MacBoot can't open its window, because one of its files is missing."

You probably started it from inside the ZIP file. Right-click the ZIP file, choose "Extract All", and start `MacBoot.exe` in the new folder. The two DLLs have to stay next to it.

### Windows asks for permission in the name of an "unknown publisher"

That's MacBoot, just before it writes the drive. Windows only lets administrators do that. It says "unknown publisher" because MacBoot isn't signed yet. The window itself runs without these rights.

## My USB drive isn't in the list

Under the list, MacBoot says why it doesn't offer a drive that it found.

| What it says | What to do |
| --- | --- |
| "… can't be used. External hard drives often hold backups." | Use a USB stick or a memory card. MacBoot never offers hard drives and SSDs, also not empty ones |
| "… can't be used. Windows, MacBoot or the installer is on it." | Copy the installer or MacBoot to the PC, then choose it there |
| "… can't be used. It's write-protected." | Slide the small lock switch on the drive, or use another one |
| "… can't be used. It doesn't answer properly. Unplug it and plug it back in." | Do that, or try another USB port |
| "No USB drive found" | Try another USB port, and connect the drive to the PC itself instead of a hub |
| "MacBoot can't tell which drive Windows runs from, so it doesn't offer any." | Restart the PC. If that doesn't help, please report it |

## Messages about the installer

| Message | What it means, and what to do |
| --- | --- |
| "This file isn't an installer package." | It has the name of a package but isn't one. Choose Apple's `InstallAssistant.pkg` |
| "This package doesn't install macOS." | It's a package for an app or an update. Choose Apple's `InstallAssistant.pkg` |
| "This installer is for a version of macOS that MacBoot can't use yet." | macOS 10.15 and older come in a different form. Choose macOS 11 or newer |
| "MacBoot doesn't recognise the contents of this macOS installer." | It may be newer than MacBoot. Look for a newer version of MacBoot |
| "This installer is incomplete." | The download stopped early. Download the file again. MacBoot's own downloads can't have this problem |
| "This installer is damaged." | Something in the file isn't what Apple put there. Delete it and download it again |
| "This package isn't signed by Apple." | Somebody changed it, or it doesn't come from Apple. Don't use it |
| "The installer file can't be read." | It was moved, its drive is gone, or another program uses it. Copy it to the PC and choose it again |

## Messages about downloads

| Message | What it means, and what to do |
| --- | --- |
| "MacBoot can't reach Apple's servers." | The PC is offline, or something blocks `apple.com`. During a download, MacBoot tries again for about a minute first. Check the connection, then choose "Continue" or "Try Again" |
| "Apple's list of installers isn't what MacBoot expected." | Often it's a network that wants you to sign in first, for example in a hotel. Open any website in a browser, then try again. If that's not it, look for a newer version of MacBoot |
| "Apple doesn't offer this installer any more." | Apple has replaced it with a newer version. Go back to the list and choose another one |
| "Parts of the download don't match Apple's checksums." | Each piece is checked when it arrives, and one was wrong three times. Something changes the data on its way, or the PC's memory is faulty. Try another connection |
| "The download can't be saved in this folder." | The drive is full, the folder is protected, or another program uses the file, for example a second MacBoot. Choose another folder |
| "The drive with this folder can't hold a file this large." | Drives formatted as FAT32 can't hold files of more than 4 GB. Choose a folder on another drive |
| "There isn't enough space for the download." | An installer has 12 to 18 GB. Make room, or choose a folder on another drive |

### Where is my download, and what is the .part file?

Downloads are in your "Downloads" folder, unless you chose another one. While a file isn't complete, its name ends in `.part`. MacBoot goes on from there the next time you choose the same version, also after a restart. If you don't want it any more, delete it.

### "This macOS is newer than MacBoot"

MacBoot makes drives from new versions of macOS too, but this one is packed in a way that MacBoot hasn't seen yet. Look for a [newer version of MacBoot](https://github.com/Hashim1999164/MacBoot/releases) first. If there is none, you can try it: MacBoot checks Apple's signature and all checksums as always, but it can't tell whether a Mac will start from the drive.

### "not for Intel Macs"

macOS 27 and newer only run on Macs with Apple silicon (M1 and later). For an Intel Mac, choose macOS 26 or older.

## Messages about the USB drive

| Message | What it means, and what to do |
| --- | --- |
| "The USB drive is too small." | macOS 11 to 13 need a drive of 16 GB, macOS 14 and newer one of 32 GB |
| "Another program is using the USB drive." | Close everything that has a file on the drive open, also windows with a command line |
| "Windows stopped MacBoot from writing to the USB drive." | Security software protects it, for example "controlled folder access" in Windows Security. Allow MacBoot there. On a company PC, ask the people who manage it |
| "Windows didn't allow MacBoot to write to the USB drive." | Somebody chose "No" when Windows asked for permission, or nobody answered for two minutes |
| "The USB drive is encrypted." | It's protected with BitLocker. Right-click it in File Explorer and choose "Format". That deletes everything on it |
| "The USB drive is write-protected." | Slide the lock switch on the drive or the card. Some companies also make USB drives read-only |
| "This isn't the drive you confirmed." | The drive was swapped, or something on it changed after you chose it. Choose it again |
| "MacBoot won't erase this drive." | Windows, MacBoot or the installer is on it, or it isn't a removable USB drive. Use another one |
| "The USB drive was disconnected." | It was unplugged, its connection is loose, or the PC went to sleep. Try another USB port, and connect the charger |
| "Windows didn't tell MacBoot which drives are connected." | A drive has stopped answering. Unplug all USB drives, and restart the PC if that doesn't help |
| "Writing to the USB drive failed." | Try another USB port. If it fails again, the drive is probably faulty |
| "The USB drive doesn't contain what MacBoot wrote to it." | The drive is faulty, or it claims to be larger than it is. Don't use it for anything important |
| "The part of MacBoot that writes the drive stopped unexpectedly." | Something ended it. The drive isn't finished. Try again |
| "Something went wrong inside MacBoot." | That's a mistake in MacBoot. Please report it, with the log |

## Afterwards, in Windows

### File Explorer doesn't show the finished drive

That's normal. The drive has a volume for Macs (HFS+), and Windows can't read those. MacBoot has read everything back and compared it before it said "Installer created".

## Afterwards, on the Mac

A MacBook Air with an M1 chip has started from a drive with macOS 27. Intel Macs and macOS 11 to 26 haven't been tried yet. If it doesn't work, it may well be MacBoot's fault, and [your result](https://github.com/Hashim1999164/MacBoot/issues/new?template=hardware-test.yml) helps to find out.

There are two kinds of Macs, and they start from a drive in different ways. If you don't know yours, open the Apple menu and choose "About This Mac": it names an Intel processor, or a chip like M1.

**On a Mac with Apple silicon (M1 and later):**

- **Turn it off completely, and plug in the drive.** Then press the power button and keep it pressed until the startup options appear. The drive shows up next to the Mac's own disk.
- **If it isn't there,** unplug it and plug it into another port. The list changes within seconds.

**On an Intel Mac:**

- **Hold the Option (⌥) key** right after turning the Mac on, until pictures of drives appear. On a keyboard made for Windows, it's the Alt key.
- **Macs with a [T2 chip](https://support.apple.com/103265)**, mostly from 2018 to 2020, refuse to start from USB until you allow it in [Startup Security Utility](https://support.apple.com/102522).
- **macOS 27 and newer** don't run on it. MacBoot's window says which Macs an installer is for.
- **If it starts and then stops,** hold Command-V while turning the Mac on. It shows lines of text then. A photo of the last ones helps.

**On both:**

- **The Mac has to be able to run that version of macOS.** Apple's installer decides that, not MacBoot.
- **Plug the drive into the Mac itself**, not into a hub.
- **The Mac needs the internet,** because the installer gets the firmware for the model [from Apple](https://support.apple.com/101578).
