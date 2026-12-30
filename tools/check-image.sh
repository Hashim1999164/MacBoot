#!/bin/bash
# Lets Apple's own tools check an image file made with "MacBoot.Lab image" or "MacBoot.Lab partial". Needs a Mac.
# The image is attached read-only and always detached again. No other disk is touched.
# usage: tools/check-image.sh <image file>
set -u
image=${1:?usage: tools/check-image.sh <image file>}
[[ -f $image ]] || { echo "\"$image\" isn't a file."; exit 2; }

# Runs a command, but not longer than the given number of seconds.
limited() { local seconds=$1; shift; perl -e 'alarm shift; exec @ARGV or die' "$seconds" "$@"; }

attached=$(limited 60 hdiutil attach -readonly -nomount -noverify -noautofsck -imagekey diskimage-class=CRawDiskImage "$image" 2>/dev/null) || { echo "macOS couldn't attach the image."; exit 1; }
disk=$(awk 'NR == 1 { print $1 }' <<< "$attached")
[[ $disk =~ ^/dev/disk[0-9]+$ ]] || { echo "Unexpected answer: $attached"; exit 1; }
mount=$(mktemp -d)
trap 'umount "$mount" 2>/dev/null; rmdir "$mount"; hdiutil detach "$disk" -quiet || echo "$disk is still attached."' EXIT
raw=${disk/disk/rdisk}
failed=0
check() { local name=$1; shift; if output=$("$@" 2>&1); then echo "ok      $name"; else echo "FAILED  $name"; echo "$output" | tail -5; failed=1; return 1; fi; }

echo "$attached"
check "FAT32 volume (fsck_msdos)" limited 60 fsck_msdos -n "${raw}s1"
check "HFS+ volume (fsck_hfs)" limited 600 fsck_hfs -fn "${raw}s2"
check "macOS opens the volume" limited 60 mount -t hfs -o rdonly,nobrowse "${disk}s2" "$mount" || { echo "Without the volume, nothing else can be checked."; exit 1; }
blessed=$(limited 30 bless --info "$mount" 2>&1)
if [[ -e $mount/System ]]; then
  check "startup program is boot.efi (bless)" grep -q "Blessed System File is .*/System/Library/CoreServices/boot.efi" <<< "$blessed"
else
  no_startup_program() { ! grep -q "Blessed System File is" <<< "$blessed"; }
  check "no startup program, because the drive has nothing for Intel Macs (bless)" no_startup_program
fi

# What Macs with Apple silicon look for, see docs/FEASIBILITY.md.
value() { limited 10 plutil -extract "$1" raw -o - "$mount/.IAPhysicalMedia"; }
marker() { value ProductVersion && value ProductBuildVersion && [[ -x "$mount/$(value AppName)/Contents/MacOS/InstallAssistant_springboard" ]]; }
check "the marker names a version, a build and an app that's there (.IAPhysicalMedia)" marker
for app in "$mount"/*.app; do
  # "--no-strict", because the default mode also refuses the app when Apple's own tools unpack it.
  check "Apple's signature on $(basename "$app") (codesign)" limited 300 codesign --verify --deep --no-strict "$app"
done
exit $failed
