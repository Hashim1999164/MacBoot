namespace MacBoot.Core.Drives;

/// <summary>
/// What tells one drive from every other. All four parts have to match. A drive letter or disk number is never enough:
/// Windows hands both out again when a drive is unplugged.
/// </summary>
public sealed record DriveIdentity(string DevicePath, string Serial, string Model, long Size);

/// <summary>A formatted part of a drive, as the user knows it.</summary>
/// <param name="Id">The volume's permanent name in Windows, "\\?\Volume{...}".</param>
/// <param name="Letter">For example "E:", or null when it has none.</param>
public sealed record DriveVolume(string Id, string? Letter, string? Label, string? FileSystem);

/// <summary>What Windows says about one drive. A fact that couldn't be read is null, and that always counts against the drive.</summary>
public sealed record DriveFacts(string DevicePath)
{
    /// <summary>The number in "PhysicalDrive2". Only valid until the drive is unplugged.</summary>
    public uint? Number { get; init; }

    public string? Vendor { get; init; }

    public string? Product { get; init; }

    /// <summary>Empty when the drive says it has none, as some cheap ones do.</summary>
    public string? Serial { get; init; }

    public long? Size { get; init; }

    public int? SectorSize { get; init; }

    public bool? IsUsb { get; init; }

    public bool? IsRemovable { get; init; }

    public bool? IsWritable { get; init; }

    /// <summary>
    /// How often Windows heard from the device that something else may be in it now. When the card in a card reader is
    /// swapped, this is all that changes: path, serial number and name belong to the reader.
    /// </summary>
    public uint? MediaChanges { get; init; }

    public IReadOnlyList<DriveVolume>? Volumes { get; init; }

    /// <summary>
    /// For example "PHOTOS (FAT32)", in an order that doesn't depend on Windows. For comparing what the user was shown with
    /// what's there later. Letters aren't part of it, because Windows can give a volume another one at any time.
    /// </summary>
    public string VolumeNames => string.Join(", ", (Volumes ?? []).Select(volume => $"{volume.Label} ({volume.FileSystem})").Order(StringComparer.Ordinal));

    /// <summary>For example "SanDisk Ultra USB 3.0".</summary>
    public string Model => string.Join(' ', new[] { Vendor, Product }.Where(part => !string.IsNullOrWhiteSpace(part)).Select(part => part!.Trim()));

    /// <summary>Null as long as any part of it is unknown.</summary>
    public DriveIdentity? Identity => Serial is not null && Vendor is not null && Product is not null && Size is { } size ? new(DevicePath, Serial, Model, size) : null;
}
