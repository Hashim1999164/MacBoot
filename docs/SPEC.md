# MacBoot specification

This is the project owner's specification. Only its form was changed: links to pictures were removed, and the pictures of the window are described in words. The rules that follow from it are in [CLAUDE.md](../CLAUDE.md). What has been built and tested so far is in [FEASIBILITY.md](FEASIBILITY.md).

The goal is to build a real, reliable, open-source Windows application, not just a beautiful interface with fake functionality.

## 1. Project vision

Build **MacBoot**, a free, open-source Windows desktop application inspired by the simplicity of Rufus.

MacBoot should allow users to create bootable macOS installation USB drives directly from Windows, using official Apple macOS installer packages.

The user should not require:

- Another MacBook.
- An existing macOS installation.
- A virtual machine.
- Paid third-party software.
- Technical knowledge.
- Terminal commands.
- Manual package extraction.
- Manual partition creation.

The entire process should happen through a simple graphical interface.

The ideal user experience is:

1. Plug in a USB drive.
2. Open MacBoot.
3. Select the USB drive.
4. Select an existing macOS `.pkg` file or download one.
5. Click **Create Installer**.
6. Wait for completion.
7. Safely eject the USB.
8. Boot the MacBook using the created installer.

The application should prioritize reliability, simplicity, transparency and compatibility over unnecessary features.

## 2. Core development rules

### Rule 1: No fake functionality

Every button, setting and feature must perform its actual intended function.

Do not create:

- Fake progress bars.
- Simulated downloads.
- Placeholder disk operations.
- Hardcoded success messages.
- Mock USB devices in production.
- Fake installer validation.
- Pretend bootable USB creation.

Never report success unless the required operations have actually completed.

If a feature cannot be implemented reliably, clearly mark it as unsupported.

### Rule 2: Keep the application minimal

MacBoot is a utility, not an enterprise dashboard.

Avoid:

- Sidebars.
- Complicated navigation.
- Account registration.
- Login screens.
- Advertisements.
- Subscription systems.
- Telemetry.
- AI assistants.
- Chat interfaces.
- Unnecessary animations.
- Excessive settings.
- Promotional banners.

The application should primarily operate from one main window.

### Rule 3: Native Windows experience

The application must feel like a proper Windows desktop utility.

It should:

- Support Windows 10 and Windows 11.
- Support light and dark themes.
- Respect system appearance.
- Support high-DPI displays.
- Start quickly.
- Use minimal memory when idle.
- Work without requiring a browser.
- Work offline when a compatible installer is already available.
- Provide a portable distribution if technically feasible.

### Rule 4: No AI slop

Do not use generic AI-generated design patterns.

Avoid:

- Purple and blue gradients.
- Giant rounded cards.
- Excessive shadows.
- Glassmorphism.
- Decorative glowing elements.
- Random floating shapes.
- Emoji-based navigation.
- Meaningless illustrations.
- Oversized headings.
- Excessive whitespace.
- Marketing language.
- Fake statistics.
- Unnecessary feature cards.

The interface should look like a carefully designed professional system utility.

Take inspiration from Rufus, Disk Utility and well-designed native Windows applications.

## 3. Visual design system

### Design direction

Use Rufus, Disk Utility on the Mac and Windows 11's own Settings as general visual references, not designs to copy exactly.

The interface should be:

- Compact.
- Clean.
- Professional.
- Familiar.
- Functional.
- Consistent.
- Easy for nontechnical users.

### Window dimensions

Suggested default window size:

- Width: 580 px.
- Height: 620 px.
- Minimum width: 480 px.
- Minimum height: 500 px.

Allow resizing where appropriate.

### Colors

Use a neutral color palette.

| | Light theme | Dark theme |
| --- | --- | --- |
| Background | `#F7F7F8` | `#202020` |
| Surface | `#FFFFFF` | `#2B2B2B` |
| Border | `#D9D9DE` | `#414141` |
| Text | `#202124` | `#F5F5F5` |
| Accent | `#0067C0` | `#60CDFF` |

Use one primary accent color. Reserve red for destructive actions and errors.

### Typography

Use Segoe UI or another appropriate native Windows system font.

Suggested sizes:

- Application title: 20 px.
- Section labels: 13–14 px.
- Input text: 14 px.
- Helper text: 12 px.
- Button text: 14 px.

Do not use decorative fonts.

### Main window layout

From top to bottom:

```plaintext
[icon] MacBoot                                       _  []  X

[icon] macOS USB Creator
       Create a bootable macOS installer
-------------------------------------------------------------
1. USB device
[ (usb)  SanDisk USB 32 GB                                v ]
28.6 GB available · Removable drive

2. macOS installer
[ (archive)  Select .pkg file                      (folder) ]
                             OR
[ (cloud)  Download from Apple                            > ]
-------------------------------------------------------------
[                     Create Installer                      ]
                            Ready
```

"Create Installer" is the only button in the accent color and fills the width of the window. This is a conceptual main window. The production interface should remain similarly compact.

### Main window behavior

The main window must contain only:

1. USB drive selection.
2. Installer selection.
3. Download option.
4. Create Installer button.
5. Progress and status.
6. Small settings and log controls when necessary.

Do not show advanced settings by default.

## 4. Application assets

Create a consistent visual identity for MacBoot.

### Application icon

The icon should feature a simple USB drive silhouette combined with a subtle installation or boot symbol.

Requirements:

- Original design.
- Recognizable at 16 × 16 pixels.
- No text inside the icon.
- No gradients.
- No excessive details.
- Suitable for Windows taskbar and Explorer.

Provide:

- `app-icon.svg`
- `app-icon.ico`
- `app-icon-16.png`
- `app-icon-32.png`
- `app-icon-64.png`
- `app-icon-128.png`
- `app-icon-256.png`

Use vector assets wherever possible.

### Interface icons

Use one consistent open-source icon library, such as Lucide.

Required icons:

- USB drive.
- Folder open.
- Download.
- File archive.
- Refresh.
- Settings.
- Information.
- Warning.
- Error.
- Check circle.
- Eject.
- Terminal or logs.

Do not mix multiple unrelated icon styles.

### Asset rules

- Keep assets inside a dedicated directory.
- Optimize image sizes.
- Include asset licensing information.
- Do not use copyrighted Apple logos as the application identity.
- Do not use unnecessary stock photographs.
- Do not generate decorative images for every screen.

## 5. USB drive detection

Automatically detect connected removable USB storage devices.

Display:

- Device name.
- Manufacturer when available.
- Capacity.
- Existing filesystem.
- Device identifier.
- Removable status.

Example:

```plaintext
SanDisk Ultra USB 3.0
32 GB • Removable • FAT32
```

### Detection rules

- Refresh the list when a USB drive is connected.
- Refresh when a USB drive is removed.
- Do not require restarting the application.
- Hide internal system disks by default.
- Never automatically select the Windows system disk.
- Never erase a disk without confirmation.
- Identify the physical disk, not just its drive letter.
- Revalidate the selected device immediately before writing.

If a USB drive is disconnected during creation, stop safely and display an understandable error.

### Destructive operation protection

Before formatting, display a confirmation dialog:

```plaintext
Erase USB drive?

SanDisk Ultra USB 3.0
32 GB

All files on this drive will be permanently deleted.

[Cancel]          [Erase and Continue]
```

Never rely exclusively on the drive letter to identify the target.

## 6. macOS installer selection

Support two methods.

### Method A: Existing package

Allow users to select an existing `.pkg` file.

Support:

- File picker.
- Drag and drop.
- File path display.
- File size display.
- Installer version detection.
- Build number detection where available.
- Package validation.

Do not assume every `.pkg` file is a valid macOS installer.

A package may contain an application, update, driver or unrelated software.

The application must distinguish supported macOS installer packages from unrelated packages.

### Method B: Download from Apple

Provide a simple installer browser.

Example:

**Download macOS**, "Official Apple installer catalog", with one line and a download button for each:

- macOS Tahoe, version 26
- macOS Sequoia, version 15
- macOS Sonoma, version 14
- macOS Ventura, version 13
- macOS Monterey, version 12
- macOS Big Sur, version 11
- macOS Catalina, version 10.15

Illustrative catalog. Actual versions and availability must come from Apple.

The application should retrieve available installers dynamically from Apple's official software catalogs.

Do not hardcode download URLs permanently.

### Download requirements

- Official Apple servers only by default.
- HTTPS.
- Download progress.
- Download speed.
- Estimated remaining time.
- Pause and resume when supported.
- Cancel download.
- Retry failed downloads.
- Check available disk space.
- Detect incomplete downloads.
- Verify package integrity where possible.
- Reuse previously downloaded packages.

Never silently download large files.

## 7. Installer compatibility

Create a version-based compatibility system.

Do not assume every macOS version uses the same installer structure.

Maintain separate handling where necessary for:

- macOS High Sierra.
- macOS Mojave.
- macOS Catalina.
- macOS Big Sur.
- macOS Monterey.
- macOS Ventura.
- macOS Sonoma.
- macOS Sequoia.
- macOS Tahoe.

Each version should have a compatibility status:

| Status       | Meaning                                         |
| ------------ | ----------------------------------------------- |
| Supported    | Tested and verified                             |
| Experimental | Implementation exists but testing is incomplete |
| Unsupported  | No reliable implementation                      |
| Unknown      | Package has not been recognized                 |

Do not advertise compatibility based only on successful extraction.

A USB drive must actually boot and launch the installer before being marked as supported.

### Hardware compatibility

Clearly distinguish:

- Intel Mac compatibility.
- Apple Silicon compatibility.
- macOS version compatibility.
- Installer media compatibility.

Creating a bootable USB does not guarantee that every Mac can install that macOS version.

Start development with a limited, explicitly tested Intel Mac target.

Apple Silicon support should be treated as a separate engineering and testing milestone.

## 8. Technical architecture

Use a modular architecture.

### Recommended stack

- C#.
- Modern .NET LTS.
- Avalonia UI.
- Windows native storage APIs.
- Open-source archive extraction libraries.
- Structured local logging.
- Automated unit and integration tests.

Keep the interface separate from disk operations.

```plaintext
MacBoot/
├── src/
│   ├── MacBoot.UI/
│   ├── MacBoot.Core/
│   ├── MacBoot.Catalog/
│   ├── MacBoot.Downloader/
│   ├── MacBoot.Packages/
│   ├── MacBoot.Storage/
│   ├── MacBoot.Filesystems/
│   ├── MacBoot.Installer/
│   └── MacBoot.Verification/
├── tests/
│   ├── MacBoot.Core.Tests/
│   ├── MacBoot.Packages.Tests/
│   └── MacBoot.Integration.Tests/
├── assets/
│   ├── icons/
│   └── branding/
├── docs/
├── LICENSE
└── README.md
```

### Architecture rules

- Follow separation of concerns.
- Use dependency injection where useful.
- Keep business logic independent of UI.
- Use asynchronous operations.
- Support cancellation.
- Never block the UI thread.
- Avoid unnecessary dependencies.
- Do not build a complicated framework inside the application.
- Use clear class and method names.
- Document nonobvious filesystem behavior.

## 9. PKG extraction engine

Implement a dedicated package inspection and extraction engine.

The engine must understand that Apple installer packages can contain multiple nested structures.

Investigate and support relevant formats, including:

- XAR archives.
- Compressed payloads.
- CPIO archives.
- Disk images.
- SharedSupport images.
- Installer application bundles.
- Apple-specific package metadata.

The extraction process should:

1. Inspect the package.
2. Identify its type.
3. Read package metadata.
4. Determine the macOS version.
5. Identify required components.
6. Extract necessary files.
7. Preserve required metadata.
8. Validate extracted content.
9. Pass verified files to the installer engine.

Do not blindly extract everything if only specific components are needed.

### Extraction requirements

- Prevent path traversal.
- Handle symbolic links correctly.
- Preserve required permissions and metadata.
- Handle Unicode filenames.
- Support large files.
- Detect corrupted archives.
- Handle insufficient disk space.
- Clean temporary files after cancellation.
- Avoid loading entire multi-gigabyte files into memory.

Use existing open-source libraries where appropriate.

Check their licenses before integrating them.

## 10. Bootable USB creation engine

This is the most important part of the project.

Do not treat it as a simple file-copy operation.

Apple's `createinstallmedia` is a macOS executable. MacBoot cannot simply run it natively on Windows.

The goal is to independently reproduce the necessary installer media structure for supported macOS versions.

### Research requirements

Before implementing this engine:

- Study Apple's documented installer creation process.
- Examine existing open-source implementations.
- Inspect known working installer media.
- Compare partition layouts.
- Investigate filesystem requirements.
- Identify required boot files.
- Identify required metadata.
- Determine version-specific differences.
- Document all findings.

Do not invent undocumented filesystem behavior.

### Disk preparation

Depending on the macOS version, the engine may require:

- GPT partitioning.
- An EFI system partition.
- An HFS+ Journaled partition.
- Version-specific installer files.
- Required boot metadata.

Do not assume APFS is always required.

Do not assume creating two partitions automatically makes the USB bootable.

Determine the correct layout for each supported installer.

### Filesystem requirements

Investigate reliable, legally redistributable Windows-compatible implementations for:

- HFS+ formatting.
- HFS+ file writing.
- Journaled filesystem support.
- GPT partition creation.
- Metadata preservation.
- Bootable disk image handling.

Do not implement filesystem support using unsafe assumptions.

If a required operation is unavailable, clearly document the limitation rather than pretending it works.

### Verification

After writing, verify:

- Target disk identity.
- Partition structure.
- Filesystem type.
- Required installer files.
- File integrity.
- Required metadata.
- Available boot components.

Separate file verification from actual boot testing.

A successful file verification is not proof that the MacBook can boot the USB.

## 11. Progress and user experience

Show real progress throughout the process.

```plaintext
Creating macOS installer                                  64%
[##############################------------------]
Writing installer files · 8.4 GB of 13.1 GB

(done)     Package validated
(done)     USB prepared
(done)     Extracting installer
(working)  Writing installer files
(waiting)  Verifying media

[                     Cancel operation                      ]
```

### Progress rules

- Report actual bytes processed where possible.
- Show the current operation.
- Show meaningful status messages.
- Use indeterminate progress when the total is unknown.
- Never fabricate percentages.
- Do not freeze the interface.
- Warn before cancelling destructive operations.

### Completion screen

```plaintext
Installer created

macOS installer files were written successfully.

You can now safely eject the USB drive.

[View Logs]          [Eject USB]
```

Only show completion after required verification succeeds.

If boot compatibility has not been verified, communicate that separately.

## 12. Error handling

Errors must be understandable to nontechnical users.

Bad:

```plaintext
Exception 0x80070005
```

Good:

```plaintext
Permission denied

MacBoot needs administrator access to prepare
the USB drive.

Restart the operation as administrator.
```

Every error should include:

- What happened.
- Why it may have happened.
- What the user can do.
- Optional technical details.

Handle:

- Invalid package.
- Unsupported macOS version.
- USB disconnected.
- USB write protection.
- Insufficient storage.
- Corrupted download.
- Extraction failure.
- Permission denied.
- Filesystem creation failure.
- Disk write failure.
- Verification failure.
- Network interruption.

Never silently swallow exceptions.

## 13. Administrator permissions

Disk formatting requires elevated permissions.

Request administrator access only when necessary.

Do not require elevation merely to:

- Open the application.
- Browse installer versions.
- Download packages.
- Select files.
- Read basic device information.

Separate privileged disk operations from the main interface where practical.

Validate all privileged operation inputs.

Never execute arbitrary commands supplied by package contents.

## 14. Open-source requirements

The project must remain free and open source.

Requirements:

- Public GitHub repository.
- Clear software license.
- No paid feature restrictions.
- No mandatory accounts.
- No proprietary cloud backend.
- No API keys required for basic functionality.
- No user tracking.
- No hidden network requests.

Choose an appropriate license after reviewing dependency compatibility.

Include:

- Installation instructions.
- Build instructions.
- Contribution guide.
- Architecture documentation.
- Supported versions.
- Known limitations.
- Dependency licenses.
- Testing procedures.
- Troubleshooting guide.

Apple's macOS installers remain subject to Apple's licensing terms. Do not redistribute Apple's proprietary installer files inside the application.

Download them directly from Apple where permitted.

## 15. Testing requirements

Testing is mandatory.

### Automated tests

Test:

- Catalog parsing.
- Version detection.
- Package identification.
- Download interruption.
- Corrupted packages.
- Disk selection.
- System disk exclusion.
- Filesystem planning.
- Cancellation.
- Error handling.
- Temporary file cleanup.

### Physical hardware testing

Test generated USB media on actual Mac hardware.

Maintain a compatibility matrix containing:

- Mac model.
- Processor architecture.
- macOS installer version.
- USB drive model.
- USB capacity.
- Boot result.
- Installer launch result.
- Installation result.

Do not mark a combination as supported without evidence.

Use disposable virtual disk images for automated destructive disk tests.

Never run automated tests against a user's physical system disk.

## 16. Development roadmap

### Phase 1: Foundation

- Create repository.
- Build application shell.
- Implement design system.
- Add USB detection.
- Add safe disk selection.
- Implement logging.

### Phase 2: Installer downloads

- Apple catalog integration.
- Version browser.
- Download manager.
- Local package cache.
- Package validation.

### Phase 3: Package extraction

- XAR inspection.
- Payload extraction.
- Disk image investigation.
- Metadata preservation.
- Installer identification.

### Phase 4: Disk engine

- Safe physical disk handling.
- GPT creation.
- Filesystem research.
- Partition verification.
- Disposable disk testing.

### Phase 5: Bootable installer

- Implement one supported macOS version.
- Reproduce required installer structure.
- Test on real Intel Mac hardware.
- Fix compatibility issues.
- Document verified results.

### Phase 6: Expansion

- Additional macOS versions.
- Improved hardware compatibility.
- Apple Silicon research.
- Portable releases.
- Installer distribution.
- Community testing.

## 17. Working instructions

These apply to everyone who develops MacBoot, human or AI:

1. Research before implementing complex disk operations.
2. Never invent APIs, libraries or filesystem capabilities.
3. Verify that dependencies actually exist.
4. Read official documentation and existing source code.
5. Implement one working feature at a time.
6. Do not generate hundreds of unnecessary files.
7. Do not overengineer simple functionality.
8. Do not replace real implementations with placeholders.
9. Do not claim something works without testing.
10. Keep the application visually minimal.
11. Avoid generic AI-generated interface designs.
12. Keep code readable and maintainable.
13. Explain important technical decisions in simple English.
14. Document unresolved technical problems.
15. Prioritize data safety above convenience.
16. Never format a disk without explicit user confirmation.
17. Never assume that successful extraction creates bootable media.
18. Maintain a working build after every milestone.
19. Use Git commits to separate meaningful changes.
20. Ask before making irreversible architectural decisions.

### First task

Do not immediately start implementing the entire application.

First, investigate existing open-source projects and determine whether the required Windows-native macOS installer creation pipeline is technically achievable.

Produce:

- A feasibility report.
- Existing repositories worth studying.
- Dependency recommendations.
- Licensing considerations.
- Supported package formats.
- Filesystem requirements.
- Known technical limitations.
- A proposed MVP.
- A testing strategy.

Then implement the application foundation.

**The final objective is a real, dependable utility that turns an official macOS installer package into bootable USB media from Windows, without requiring another Mac.**

That is the entire purpose of MacBoot. Everything else is secondary.
