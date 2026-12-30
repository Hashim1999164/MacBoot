# Architecture

## The projects

```text
MacBoot.UI  (not built yet)
   |
   v
MacBoot.Installer ------> MacBoot.Storage --------.
   |        |                                     |
   |        '-----------> MacBoot.Verification    |
   v                              |               |
MacBoot.Packages                  |               |
   |                              |               |
   v                              v               v
MacBoot.Filesystems --------> MacBoot.Core <------'
```

| Project | What it does | What it must not do |
| --- | --- | --- |
| `Core` | Reading and writing bytes, checksums, property lists, messages for the user, and the decision which drives may be erased | know anything about Windows |
| `Filesystems` | GUID partition table, FAT32, HFS+ | |
| `Packages` | Recognises Apple's packages and opens everything inside them | write anything |
| `Verification` | Reads a finished drive and compares it with what should be on it | trust the code that wrote it |
| `Storage` | The only project that talks to disks, and to Windows directly. Windows only. | know what's being written |
| `Installer` | Puts it all together: what goes on a drive, in which order, and the process with administrator rights | |

Catalog and Downloader follow when there is code for them.

## From package to drive

`InstallerBuilder` works in three steps:

1. **Prepare** reads the whole package and compares it with Apple's checksums. At the same time it goes through writing everything into a volume that keeps nothing. An installer that is damaged or has an unknown structure is found here, before anything is erased.
2. **Write** erases the drive and writes the partitions. The partition table comes last, so an interrupted drive never looks finished.
3. **Verify** reads the drive back, from the partition table down to every byte of every file, and compares it with the plan from step 1.

Only when Verify returns is the drive called finished. It proves that the drive holds what it should. It doesn't prove that a Mac starts from it.

Nothing is unpacked to the PC's disk. Files go from the package to the drive in one stream, so there are no temporary files to clean up, and memory use doesn't depend on the size of the package.

## Keeping the wrong disk safe

There are several independent layers, because this is the mistake that must not happen:

1. **`DriveSafety.Judge`** in Core is the only place that says yes or no. It needs every fact about a drive. One missing fact is a no.
2. **`ConnectedDrives`** collects the facts and finds the disks that Windows starts from, that Windows and MacBoot run from, and that hold the installer. If that isn't certain, no drive is offered at all. When it's the installer that can't be found, MacBoot says so and doesn't blame the drives.
3. **`HeldDrive`** keeps a drive from being swapped unnoticed. MacBoot takes hold of the drive before it asks the user to confirm it, and the question shows what was read after that. Windows drops the hold when the drive is unplugged, so another drive in the same port is noticed, even one with the same name, size and serial number.
4. `HeldDrive` is also the only way to open a disk for writing. It looks the drive up again, judges it again, and compares its device path, serial number, model and size again, the last time through the very handle it's going to write with.
5. **The card in a card reader** can be swapped while the hold lasts, because path, name and serial number belong to the reader. But the reader reports it, and Windows counts these reports. MacBoot compares the count before every single write. A loose connection raises the count too. Then MacBoot stops without need, which does no harm.
6. **The name of the card** can be the wrong one. When a card was swapped within about a second, Windows 11 went on giving the name and format of the card before, and the count can't tell if that happened before MacBoot took hold of the drive. Windows notices as soon as somebody reads from the volume, so MacBoot reads the first sector before it asks for the name. Without administrator rights, only the account on the PC's own screen may do that. So the request also says which names the user was shown, and the process that writes compares them with the ones on the drive: once after it has locked the drive for the first time, and once more right before it erases anything.
7. **Locks:** every volume on the drive is locked first. Windows refuses the lock while any file on it is open, and MacBoot never forces it. If any volume of the PC doesn't say which disk it's on, nothing is erased, because it could be on this one. Only DVD drives and volumes that other programs make up, like RAM disks, are known not to be.

## The process with administrator rights

The window runs without administrator rights. To write a drive, MacBoot starts itself a second time, and Windows asks the user for permission.

That can't be avoided. [Microsoft's page](https://learn.microsoft.com/previous-versions/windows/drivers/storage/acls-and-the-device-stack) about the rights on disks says that whoever sits at the PC has full access to removable ones. On Windows 11, that's only true for the volumes on them. Opening the whole disk, which holds the partition table, fails with "access denied" for a normal account and also for an administrator who hasn't given permission yet, even for reading. Everything that's needed to tell the drives apart can be asked without any rights.

```text
window                                            worker (administrator)
  | holds the drive, asks the user to confirm it      |
  |                                                   |
  | start again as administrator, with a pipe's name  |
  |-------------------------------------------------->|
  | the request: installer, identity of the drive,    |
  | names of its volumes                              |
  |-------------------------------------------------->|
  |                                                   | checks both again, holds the drive too
  |<--------------------------------------------------|
  | is it still the same drive for the window?        |
  | then one byte: "go ahead"                         |
  |-------------------------------------------------->|
  |                                                   | does the job
  |<--------------------------------------------------|
  | progress, notes for the log, how it ended         |
  | any other byte, at any time: "stop"               |
  |-------------------------------------------------->|
```

- The worker can do one thing: put an installer signed by Apple on a removable USB drive. It takes no other commands.
- Everything in the request is checked again, as if the window couldn't be trusted.
- The drive could be swapped while Windows asks for permission, and the worker starts too late to see that. That's why it waits for "go ahead". For a moment both processes hold the drive, so it's certain that they mean the same one.
- What the worker says is believed. So only programs with administrator rights can open the pipe, and the window sends away every process except the one it started.
- If the window disappears, the worker stops. If the worker disappears or says something that makes no sense, the window says so. None of this ever turns into "finished".
- The request goes through the pipe because Windows limits the length of a command line for programs started this way.
- [The pipe has no buffer](https://learn.microsoft.com/windows/win32/api/namedpipeapi/nf-namedpipeapi-createnamedpipew), so whoever writes waits until the other side has read it. That's why the worker goes on reading until the window closes its end, even after "stop". A "go ahead" may still be on its way, and if nobody read it, both sides would wait forever.

The worker also asks Windows not to go to sleep. On battery, some laptops do so anyway, so the window should ask the user to plug in the charger. This is all in `Worker.cs`, `WorkerClient.cs`, `InstallerRequest.cs` and `InstallerJob.cs`.

## What keeps a drive from being erased

Open files, a write-protection switch, security software, a company's rules, BitLocker: there are many reasons why Windows may refuse. Checking the installer takes minutes, and nobody should hear of such a reason only after that. So the worker opens and locks the drive once before the check, writes nothing, and lets it go. After the check it does all of this again, together with every comparison from the list above, right before the first write.

Some of these reasons can be seen even earlier. A drive is listed as write-protected, without any administrator rights, if the disk or one of its volumes says so. Both have to be asked. The disk knows about a switch on the drive and about Windows's setting to keep all USB drives read-only. Only the volume knows about a company's rule that drives without BitLocker may not be written, or about a partition that's marked as read-only. In these two cases, Windows refuses writes inside that volume, and only there. On one test drive, MacBoot had already erased the end and the beginning, which lie outside, when it was refused.

**BitLocker** needs a check of its own, because Windows doesn't refuse in time. It lets MacBoot lock the volume of an unlocked BitLocker drive and erase the first GB, and only then refuses the places where BitLocker keeps its own data. BitLocker sits between the volume and the disk, so MacBoot reads the first sector of the volume from both sides. If the two aren't the same, the drive is encrypted, and MacBoot refuses it while everything is still on it. The user can format such a drive in File Explorer, even without knowing its password.

Only controlled folder access, a part of Windows Security that's off by default, can't be noticed before the first write. It refuses that one, so nothing is erased then either.

## What the window has to allow for

Tests on Windows 11 showed a few things that only the window can deal with:

- **Read the list of drives again whenever it's opened.** `ConnectedDrives.Watch` tells when a drive comes or goes, but not when a card is put into a card reader that stays plugged in.
- **Show the names of the volumes in the question, and take hold of the drive again before every question.** The worker only erases a drive with exactly the names that the user was shown. After a run that wrote something, they aren't the same any more. A volume without a name or format isn't necessarily empty: it only means that Windows can't read it, or that this account may not.
- **Tell a missing installer apart from an unsuitable drive.** When the chosen file is gone, `ConnectedDrives.FindDisksInUse` fails with a message about the file. That belongs next to the installer, and the drives stay in their list.
- **Compare the sizes before asking anything.** The worker refuses a drive that's too small, but by then the user has already confirmed the drive and given permission.
- **Notice at once when the drive is unplugged during the check.** The worker only looks at the drive again when the check is over, which can be minutes later. The window holds the drive too and can ask at any time.
- **Cancel with `CancelAsync`.** Cancelling writes to the pipe, and that takes until the worker has read it. The thread that draws the window shouldn't wait for that.
- **Say whether anything was erased.** If the job ends before `BuildStage.PreparingDrive` was reported, everything is still on the drive. After that, it isn't.
- **Keep the technical details of an error out of the log as they are.** .NET puts the whole path of a file into some of its messages, for example when the installer's own drive is unplugged. The log may hold the kind of the error and its number.
- **Explorer doesn't show a finished drive at all**, because Windows can't read HFS+. The last screen has to say that this is normal, or people will think that their drive is broken.
- **Windows asks for permission in the name of an "unknown publisher"** until MacBoot is signed with a certificate.

## Files from strangers

A package comes from the internet, so its contents are treated as hostile until the signature has been checked, and with care after that:

- Sizes and positions are checked before anything is read or any memory is reserved.
- XML is read in one place, `SafeXml`, without external references and with a limit on nesting.
- Paths can't leave the installer app. Links are stored on the drive as links and never followed.
- Nothing inside a package is ever run.

Apple's signature is checked by MacBoot itself, against Apple's root certificate only. Whatever certificates the PC trusts play no part, and nothing is looked up online. Expired certificates are accepted, because Apple's certificates for old installers have expired.

Only bytes that the signature covers are ever used. In every package measured so far, 1,024 bytes at the end of the file aren't covered: they make the whole file open as a disk image on a Mac. MacBoot finds the image through the signed copy of that description, and refuses the package if the two don't say the same.

## Errors

Every problem the user can meet is a `Problem` in `Core/Problems.cs`: what happened, why it may have happened, what to do. Technical details travel along as the inner exception and only show up in the log and under "details". A message only says "nothing was erased" if that's certain at that point.

## Logging

Any part can write a line with `Log.Write`. The window decides where it goes. Lines from the worker arrive through the pipe. Serial numbers, device paths and folder names never go into the log.

If MacBoot should ever crash, Windows would send a report about it to Microsoft, depending on the PC's settings. [`SetErrorMode`](https://learn.microsoft.com/windows/win32/api/errhandlingapi/nf-errhandlingapi-seterrormode) keeps it from doing that. A note about the crash stays in the PC's own event log.
