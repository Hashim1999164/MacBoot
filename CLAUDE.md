# MacBoot rules

MacBoot is a Windows 10/11 desktop utility that turns an official Apple macOS installer into a bootable USB drive, without another Mac. It erases disks, so a mistake here destroys someone's data.

These rules bind every contributor, human or AI. They override convenience, speed and style. If a task needs a rule broken, stop and ask the project owner. Rules marked **[test]** are enforced by `tests/MacBoot.Rules.Tests`; never weaken a test to make a change pass.

Full product spec: `docs/SPEC.md`. What is technically proven and what is not: `docs/FEASIBILITY.md`.

## 1. Data safety

1. Never write to, format, or open a physical disk for writing without the user confirming that exact disk in a dialog that shows its name and size.
2. Only offer disks that are attached over USB **and** report removable media. External hard drives, internal disks, and anything Windows boots from, runs from, or that MacBoot itself runs from are never offered. **[test]**
3. When a fact about a disk can't be read, treat the disk as unsafe. Never guess in the user's favour. **[test]**
4. Identify a disk by its device path, serial, model and size together. Never by drive letter, and never by disk number alone. **[test]**
5. Re-read the disk and compare its identity immediately before the first write. Any difference stops the operation. **[test]**
6. Never pre-select a drive. The user picks it. **[test]**
7. Raw device access lives in `MacBoot.Storage` only. **[test]**
8. Automated tests never touch a physical disk for writing. Use image files or virtual disks.
9. Never run `diskpart`, `cmd`, PowerShell, or any other program to change a disk, and never execute anything found inside a package. **[test]**

## 2. Honesty

1. No fake anything: no simulated progress, no mock devices, no placeholder operations, no hardcoded success, no delays that imitate work. **[test]**
2. A control that can't do its job yet is disabled and says so in plain words. It is never wired to a stub.
3. Progress shows real bytes. If the total is unknown, show indeterminate progress. Never invent a percentage or a time.
4. "Success" appears only after verification passes. File verification is not proof of booting: say which one happened.
5. A macOS version is **Supported** only after its USB has booted and launched the installer on real Mac hardware, with the result recorded in `docs/COMPATIBILITY.md`.
6. Never claim something works without having run it. Say what was tested, where, and what was not.
7. Never invent an API, library, file format detail or filesystem behaviour. Cite the source, or test it and write the result down.

## 3. Interface

1. One main window. No sidebar, navigation, accounts, login, ads, telemetry, assistant, chat, or promotional content.
2. Colours come only from `src/MacBoot.UI/Theme/Palette.axaml`, which matches the palette in the spec. One accent colour. Red is only for errors and destructive actions. **[test]**
3. Banned: gradients, shadows, blur, glass, acrylic, glow, decorative shapes, corner radius above 8, emoji. **[test]**
4. Text is Segoe UI, 12 to 20 px. **[test]**
5. Icons are Lucide only, from `Theme/Icons.axaml`. No Apple logo anywhere.
6. Follow the system light/dark setting. Everything must work at 100% to 200% scaling and by keyboard alone.
7. Words are short and plain. No marketing, no jargon, no exception text in the main message.
8. Every error says what happened, why it may have happened, and what to do. Technical details are optional extra. **[test]**
9. No new setting unless the app can't choose correctly by itself.

## 4. Architecture

1. `MacBoot.Core` has no dependency on UI, Windows APIs or other MacBoot projects. `MacBoot.UI` holds no disk, package or network logic. **[test]**
2. Create a project only when it has real code. No empty projects, no "for later" interfaces.
3. Nothing slow runs on the UI thread. Long operations take a `CancellationToken` and stop safely.
4. Never load a whole package or disk image into memory. Stream it, and cap every size read from a file before allocating. **[test]**
5. Treat package contents as hostile: validate offsets and lengths, reject path traversal, disallow DTDs. **[test]**
6. No swallowed exceptions. Catch what you can handle, log it, and tell the user when it affects them. **[test]**
7. The app starts without administrator rights. Only the disk-writing step may ask for them, and it validates all of its inputs again. **[test]**
8. Document any filesystem behaviour that isn't obvious, next to the code, with its source.

## 5. Network and privacy

1. The app talks only to Apple servers, only over HTTPS, and only when the user asks. **[test]**
2. Never start a large download without showing its size first.
3. Never hardcode a package download URL. Read it from Apple's catalog. **[test]**
4. No telemetry, no accounts, no API keys, no hidden requests.
5. Logs stay on the PC. They never contain full serial numbers or folder paths. **[test]**

## 6. Dependencies and licensing

1. MacBoot is GPL-3.0-or-later. Every dependency must be compatible and listed in `THIRD-PARTY-NOTICES.md`. **[test]**
2. Add a dependency only when writing it ourselves would be worse. Check that it exists, is maintained, and what it's licensed under.
3. Never ship, commit or upload Apple's files, not even in tests. Build small synthetic fixtures instead.
4. Learn how Apple's installer media works from public documentation and from looking at finished media. Don't decompile Apple's binaries.
5. Apple's own HFS source is under the APSL, which is incompatible with the GPL. Read Apple's format documentation; don't copy that code.

## 7. Working method

1. One feature at a time, finished and tested, before the next. Follow the phases in `docs/SPEC.md`.
2. Every change leaves `main` building with zero warnings and all tests passing.
3. A bug fix starts with a test that fails.
4. Ask before any decision that is hard to undo: licence, on-disk layout, dropping a macOS version, a new privileged component.
5. Commits are small and say why. Keep docs true in the same commit that changes the behaviour.
6. When something fails, report it with its output. Don't hide it, skip it, or retry until it passes.

## Commands

```bash
dotnet build
dotnet test
dotnet publish src/MacBoot.UI -c Release -r win-x64 -o artifacts/win-x64
```

The projects build on Windows, macOS and Linux. The app itself runs only on Windows. `docs/TESTING.md` explains Wine, CI and hardware testing, and what each one can and can't prove.
