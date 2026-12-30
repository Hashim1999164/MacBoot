#!/usr/bin/env python3
"""Compares an image file made with "MacBoot.Lab image" with Apple's package, file by file. Needs a Mac.

It uses macOS and Python, and no code of MacBoot, so a mistake in MacBoot can't hide itself. Both files are attached
read-only and always detached again. Nothing is installed, and no other disk is touched.

usage: python3 -I tools/compare-image.py <image file> <InstallAssistant.pkg>
"""
import hashlib, os, plistlib, re, stat, struct, subprocess, sys, tempfile, zipfile

BLOCK = 1 << 24
STARTUP = "AssetData/boot/"
MANIFESTS = STARTUP + "Firmware/Manifests/InstallerBoot/"
CHECKSUMS = "AssetData/Restore/BaseSystem.chunklist"
MARKER, ICON = ".IAPhysicalMedia", ".VolumeIcon.icns"
problems = []


def main(image, package):
    with tempfile.TemporaryDirectory() as folder:
        drive, shared = os.path.join(folder, "drive"), os.path.join(folder, "shared")
        os.mkdir(drive), os.mkdir(shared)
        run("xar", "-x", "-f", package, "-C", folder, "Bom")
        disks = []
        try:
            disks.append(attach("-nomount", "-imagekey", "diskimage-class=CRawDiskImage", image))
            run("mount", "-t", "hfs", "-o", "rdonly,nobrowse,owners", disks[0] + "s2", drive)
            disks.append(attach("-nobrowse", "-mountpoint", shared, "-imagekey", "diskimage-class=CUDIFDiskImage", package))
            compare(drive, package, shared, os.path.join(folder, "Bom"))
        finally:
            subprocess.run(["umount", drive], capture_output=True)
            for disk in disks:
                subprocess.run(["hdiutil", "detach", disk, "-quiet"])
    print(f"{len(problems)} problems" if problems else "Everything is the same as in Apple's package.")
    return 1 if problems else 0


def compare(drive, package, shared, bom):
    found = {}
    for root, folders, files in os.walk(drive):
        for name in folders + files:
            path = os.path.join(root, name)
            found[os.path.relpath(path, drive)] = os.lstat(path)
    app = next(name for name in os.listdir(drive) if name.endswith(".app"))
    copy = f"{app}/Contents/SharedSupport/SharedSupport.dmg"

    expect(same(os.path.join(drive, copy), package), f"the copy of the package ({os.path.getsize(package):,} bytes)")
    compare_app(drive, app, found, bom, ignore={copy, os.path.dirname(copy)})
    icons = [os.path.join(drive, icon) for icon in found if icon.startswith(app + "/") and icon.endswith(".icns")]
    expect(any(same(icon, os.path.join(drive, ICON)) for icon in icons), "the icon of the drive is one of the app's")
    compare_marker(drive, app, shared)
    compare_startup_files(drive, app, found, shared)


def compare_app(drive, app, found, bom, ignore):
    """Apple packs a list with the app: rights, owner, size and checksum of every file."""
    listed, wrong = set(), []
    for line in run("lsbom", bom).splitlines():
        name, mode, owner, *rest = line.split("\t")
        path = re.sub(r"^\./(Applications/)?", "", name)
        if path != app and not path.startswith(app + "/"):
            continue
        listed.add(path)
        info, mode, full = found.get(path), int(mode, 8), os.path.join(drive, path)
        if info is None or info.st_mode != mode or f"{info.st_uid}/{info.st_gid}" != owner:
            wrong.append(path)
        elif stat.S_ISLNK(mode) and os.readlink(full) != rest[2]:
            wrong.append(path)
        elif stat.S_ISREG(mode) and [str(info.st_size), run("cksum", full).split()[0]] != rest[:2]:
            wrong.append(path)
    wrong += [path for path in found if path.startswith(app + "/") and path not in listed | ignore]
    expect(listed and not wrong, f"the app ({len(listed):,} files, folders and links)", wrong)


def compare_marker(drive, app, shared):
    """Macs with Apple silicon list a drive if this file has all three values and the app is there."""
    with open(os.path.join(drive, MARKER), "rb") as file:
        marker = plistlib.load(file)
    versions = set()
    for root, _, files in os.walk(shared):
        for name in files:
            if name.endswith("_MacSoftwareUpdate.xml"):
                with open(os.path.join(root, name), "rb") as file:
                    versions |= {(asset["OSVersion"], asset["Build"]) for asset in plistlib.load(file)["Assets"]}
    version = (marker.get("ProductVersion"), marker.get("ProductBuildVersion"))
    expect(marker.get("AppName") == app and versions == {version}, f"the marker names the app and macOS {' '.join(map(str, version))}, like the package")


def compare_startup_files(drive, app, found, shared):
    archives = [os.path.join(root, name) for root, _, files in os.walk(shared) for name in files if name.endswith(".zip")]
    archives = [archive for archive in map(zipfile.ZipFile, archives) if any(name.endswith("/bootbase.efi") for name in archive.namelist())]
    if not archives:
        others = [path for path in found if path != app and not path.startswith(app + "/") and path not in (MARKER, ICON)]
        expect(not others, "the package has no startup files for Intel Macs, and the drive has none", others)
        return
    expect(len(archives) == 1, "exactly one archive in the package holds startup files")
    archive, count, wrong = archives[0], 0, []
    names = set(archive.namelist())
    for path, info in sorted(found.items()):
        if path.startswith(app + "/") or path in (MARKER, ICON) or not stat.S_ISREG(info.st_mode):
            continue
        full, name = os.path.join(drive, path), os.path.basename(path)
        if name == "BaseSystem.dmg":
            expect(matches_checksums(full, archive.read(CHECKSUMS)), f"the recovery system ({info.st_size:,} bytes) against Apple's checksums")
            expect(subprocess.run(["hdiutil", "verify", "-quiet", full]).returncode == 0, "the recovery system is a valid disk image (hdiutil)")
            continue
        source = (CHECKSUMS if name == "BaseSystem.chunklist"
                  else MANIFESTS + path if name.endswith(".im4m")
                  else STARTUP + "Firmware/System/Library/CoreServices/bootbase.efi" if name in ("boot.efi", "bootbase.efi")
                  else STARTUP + name if name in ("SystemVersion.plist", "PlatformSupport.plist")
                  else STARTUP + path)
        if source in names:
            count += 1
            with open(full, "rb") as ours, archive.open(source) as apples:
                if digest(ours) != digest(apples):
                    wrong.append(path)
        else:
            with open(full, "rb") as ours:
                print(f"note    MacBoot wrote {path} itself: {plistlib.load(ours)}")
    expect(count and not wrong, f"the startup files ({count})", wrong)


def matches_checksums(path, checksums):
    """The recovery system is wrapped inside the package. Layout of the list: bsd/kern/chunklist.h in Apple's XNU."""
    magic, header, _, method, _, _, count, first = struct.unpack("<4sIBBBBQQ", checksums[:28])
    if magic != b"CNKL" or header != 36 or method != 1 or count == 0:
        return False
    with open(path, "rb") as file:
        for entry in range(first, first + 36 * count, 36):
            size, expected = struct.unpack("<I32s", checksums[entry:entry + 36])
            if hashlib.sha256(file.read(size)).digest() != expected:
                return False
        return not file.read(1)


def same(first, second):
    with open(first, "rb", 0) as a, open(second, "rb", 0) as b:
        while True:
            left, right = a.read(BLOCK), b.read(BLOCK)
            if left != right or not left:
                return left == right


def digest(stream):
    result = hashlib.sha256()
    while block := stream.read(BLOCK):
        result.update(block)
    return result.digest()


def expect(good, what, details=()):
    print(("ok      " if good else "WRONG   ") + what + "".join(f"\n          {detail}" for detail in list(details)[:10]), flush=True)
    if not good:
        problems.append(what)


def attach(*arguments):
    disk = run("hdiutil", "attach", "-readonly", "-noverify", "-noautofsck", *arguments).split()[0]
    if not re.fullmatch(r"/dev/disk\d+", disk):
        raise SystemExit(f"Unexpected answer from hdiutil: {disk}")
    return disk


def run(*command):
    result = subprocess.run(command, capture_output=True, text=True)
    if result.returncode != 0:
        raise SystemExit(f"{command[0]} failed: {result.stderr.strip()}")
    return result.stdout


if __name__ == "__main__":
    if len(sys.argv) != 3 or not all(map(os.path.isfile, sys.argv[1:])):
        raise SystemExit(__doc__)
    sys.exit(main(*sys.argv[1:]))
