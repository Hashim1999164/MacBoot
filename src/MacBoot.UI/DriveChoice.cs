using MacBoot.Core;
using MacBoot.Core.Drives;

namespace MacBoot.UI;

/// <summary>A drive in the words the user sees.</summary>
/// <param name="Name">For example "SanDisk Ultra USB 3.0".</param>
/// <param name="Size">For example "32.0 GB".</param>
/// <param name="Contents">What Windows finds on it, for example "PHOTOS (E:), FAT32".</param>
/// <param name="Number">Goes up when the card in a card reader is swapped, and then this is another drive.</param>
internal sealed record DriveChoice(DriveIdentity Identity, string Name, string Size, string Contents, uint Number, uint MediaChanges)
{
    /// <summary>For the list, for example "32.0 GB · Removable · PHOTOS (E:), FAT32 · Disk 2".</summary>
    public string Details => $"{Size} · {About}";

    /// <summary>For the line under the list, where the size is in the box already.</summary>
    public string About => $"Removable · {Contents} · Disk {Number}";

    public string NameAndSize => $"{Name} · {Size}";

    /// <summary>For screen readers, which read out an entry of the list with this.</summary>
    public override string ToString() => $"{Name}, {Details}";

    /// <summary>Only for drives that <see cref="DriveSafety"/> allows. About those, everything is known.</summary>
    public static DriveChoice From(DriveFacts facts) =>
        new(facts.Identity!, NameOf(facts), ByteSize.Format(facts.Size!.Value), Describe(facts.Volumes!), facts.Number!.Value, facts.MediaChanges!.Value);

    public static string NameOf(DriveFacts facts) => facts.Model.Length > 0 ? facts.Model : "USB drive";

    /// <summary>Whether this is still the same drive with the same thing in it, whatever it may be called by now.</summary>
    public bool IsSameAs(DriveChoice other) => Identity == other.Identity && MediaChanges == other.MediaChanges;

    private static string Describe(IReadOnlyList<DriveVolume> volumes)
    {
        var known = volumes.Where(volume => volume.FileSystem is not null).Select(volume => $"{Name(volume)}{volume.FileSystem}").ToList();
        return known.Count > 0 ? string.Join(" and ", known) : "Empty or not readable in Windows";

        static string Name(DriveVolume volume) => (string.IsNullOrWhiteSpace(volume.Label), volume.Letter) switch
        {
            (true, null) => string.Empty,
            (true, { } letter) => $"{letter} ",
            (false, null) => $"{volume.Label}, ",
            (false, { } letter) => $"{volume.Label} ({letter}), ",
        };
    }
}
