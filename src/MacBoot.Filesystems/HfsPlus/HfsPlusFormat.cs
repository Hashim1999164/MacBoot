namespace MacBoot.Filesystems.HfsPlus;

/// <summary>Constants from Apple's technical note TN1150, "HFS Plus Volume Format".</summary>
internal static class HfsPlusFormat
{
    public const ushort Signature = 0x482B; // "H+"
    public const ushort CaseSensitiveSignature = 0x4858; // "HX"
    public const int HeaderSize = 512;
    public const short FolderRecord = 1;
    public const short FileRecord = 2;
    public const short FolderThread = 3;
    public const short FileThread = 4;
    public const int FolderRecordSize = 88;
    public const int FileRecordSize = 248;

    /// <summary>HFS+ counts seconds from 1 January 1904, UTC.</summary>
    private const long SecondsFrom1904To1970 = 2_082_844_800;

    public static uint ToMacTime(DateTimeOffset time) =>
        (uint)Math.Clamp(time.ToUnixTimeSeconds() + SecondsFrom1904To1970, 0, uint.MaxValue);

    public static DateTimeOffset FromMacTime(uint seconds) =>
        DateTimeOffset.FromUnixTimeSeconds(seconds - SecondsFrom1904To1970);
}
