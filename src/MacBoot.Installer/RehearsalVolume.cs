using MacBoot.Core;

namespace MacBoot.Installer;

/// <summary>
/// Takes everything that's written to it and keeps none of it. Writing here first goes through every step of the real
/// thing, so whatever is wrong with an installer comes to light while the user's drive is still untouched.
/// </summary>
internal sealed class RehearsalVolume : BlockDevice
{
    /// <summary>Far more than the largest installer needs.</summary>
    public override long Length => 1L << 38;

    public override int SectorSize => 512;

    public override void Flush()
    {
        // Nothing was kept, so there's nothing to wait for.
    }

    protected override void ReadCore(long offset, Span<byte> buffer) => throw new NotSupportedException();

    protected override void WriteCore(long offset, ReadOnlySpan<byte> data)
    {
        // Deliberately dropped.
    }
}
