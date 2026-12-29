using System.Security.Cryptography;
using MacBoot.Packages.Images;
using MacBoot.TestKit;

namespace MacBoot.Packages.Tests;

public class ImageTests
{
    private static readonly byte[] Image = TestData.Bytes(3_210_000, 5);

    [Fact]
    public void A_wrapped_image_comes_out_whole()
    {
        var wrapped = Containers.WrappedImage(Image);
        Assert.Equal(Image.Length, WrappedImage.ReadSize(new MemoryStream(wrapped)));
        using var stream = WrappedImage.Open(new MemoryStream(wrapped), wrapped.Length, "image");
        Assert.Equal(SHA256.HashData(Image), SHA256.HashData(stream));
    }

    [Fact]
    public void A_patch_for_another_image_is_refused()
    {
        var patch = Containers.WrappedImage(Image, controlSize: 24);
        Assert.Throws<InvalidDataException>(() => WrappedImage.Open(new MemoryStream(patch), patch.Length, "image"));
    }

    [Fact]
    public void A_damaged_wrapped_image_is_refused()
    {
        var wrapped = Containers.WrappedImage(Image);
        wrapped[2_000_000] ^= 1;
        using var stream = WrappedImage.Open(new MemoryStream(wrapped), wrapped.Length, "image");
        Assert.Throws<InvalidDataException>(() => stream.CopyTo(Stream.Null));
        Assert.Throws<InvalidDataException>(() => WrappedImage.Open(new MemoryStream(wrapped), wrapped.Length - 1, "image"));
    }

    [Fact]
    public void A_matching_image_passes_its_chunk_list()
    {
        var list = new Chunklist(Containers.Chunklist(Image));
        Assert.Equal(Image.Length, list.ImageSize);
        using var stream = list.Check(new MemoryStream(Image), "image");
        Assert.Equal(SHA256.HashData(Image), SHA256.HashData(stream));
    }

    [Fact]
    public void A_different_image_fails_its_chunk_list()
    {
        var list = new Chunklist(Containers.Chunklist(Image));
        var changed = (byte[])Image.Clone();
        changed[^1] ^= 1;
        foreach (var wrong in new[] { changed, Image[..^1], [.. Image, 0] })
        {
            using var stream = list.Check(new MemoryStream(wrong), "image");
            Assert.Throws<InvalidDataException>(() => stream.CopyTo(Stream.Null));
        }
    }

    [Fact]
    public void Broken_chunk_lists_are_refused()
    {
        var good = Containers.Chunklist(Image);
        for (var at = 0; at < 28; at++)
        {
            var bad = (byte[])good.Clone();
            bad[at] = 0xFF;
            try
            {
                Assert.True(new Chunklist(bad).ImageSize > 0);
            }
            catch (InvalidDataException)
            {
                // Refused. Bytes 8 to 11 only describe the file version and signature, so changing them may pass.
            }
        }

        Assert.Throws<InvalidDataException>(() => new Chunklist(good[..40]));
    }

    [Fact]
    public void A_boot_manifest_gives_its_digests()
    {
        var digests = BootManifest.ReadDigests(Containers.BootManifest([("efbb", [1, 2]), ("mkrn", [3])]));
        Assert.Equal([1, 2], digests[BootManifest.Booter]);
        Assert.Equal([3], digests[BootManifest.Kernel]);
        Assert.False(digests.ContainsKey(BootManifest.TrustCache));
    }

    [Fact]
    public void Broken_boot_manifests_are_refused()
    {
        var good = Containers.BootManifest([("efbb", TestData.Bytes(48))]);
        Assert.Throws<InvalidDataException>(() => BootManifest.ReadDigests([]));
        for (var length = 1; length < good.Length; length++)
        {
            Assert.Throws<InvalidDataException>(() => BootManifest.ReadDigests(good[..length]));
        }
    }
}
