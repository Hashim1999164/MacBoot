namespace MacBoot.Verification;

/// <summary>
/// One thing that should be on the finished drive, noted from the installer package and never from the drive. A file
/// has the SHA-256 of its contents, a link has the path it points to, and a folder has neither.
/// </summary>
public sealed record RecordedItem(string Path, int Mode, uint UserId, uint GroupId, DateTimeOffset Modified, long Size, string? Sha256 = null, string? Target = null);

/// <summary>Everything the verifier compares a finished drive with.</summary>
/// <param name="BootFile">The file that the firmware of an Intel Mac starts. Null if the drive has nothing for Intel Macs.</param>
public sealed record MediaRecord(string VolumeName, string? BootFile, IReadOnlyList<RecordedItem> Items);
