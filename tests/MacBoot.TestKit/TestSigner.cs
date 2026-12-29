using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using MacBoot.Packages.Xar;

namespace MacBoot.TestKit;

/// <summary>A throwaway copy of Apple's chain of certificates, made anew for every test run.</summary>
internal sealed class TestSigner
{
    private static readonly DateTimeOffset Start = new(2006, 4, 25, 0, 0, 0, TimeSpan.Zero);
    private readonly RSA _signerKey = RSA.Create(2048);

    public TestSigner(string authority = "Apple Software Update Certification Authority", string signer = "Software Update", bool authorityMayIssue = true)
    {
        using var rootKey = RSA.Create(2048);
        using var authorityKey = RSA.Create(2048);
        const string Root = "Apple Root CA";

        // The signing certificate has expired, like those in Apple's older installers.
        Certificates =
        [
            Issue(signer, _signerKey, authority, authorityKey, mayIssue: null, years: 4),
            Issue(authority, authorityKey, Root, rootKey, authorityMayIssue, years: 28),
            Issue(Root, rootKey, Root, rootKey, mayIssue: true, years: 29),
        ];
    }

    public static TestSigner Default { get; } = new();

    public IReadOnlyList<byte[]> Certificates { get; }

    public PackageTrust Trust => new(SHA256.HashData(Certificates[2]));

    public byte[] Sign(byte[] hash) => _signerKey.SignHash(hash, HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1);

    /// <summary>
    /// Signs with the bare key. The shorter ways of doing this attach the private key to a certificate, for which .NET
    /// needs a temporary keychain on macOS, and not every machine that runs tests allows that.
    /// </summary>
    private static byte[] Issue(string name, RSA key, string issuer, RSA issuerKey, bool? mayIssue, int years)
    {
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        if (mayIssue is { } allowed)
        {
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(allowed, false, 0, true));
        }

        var generator = X509SignatureGenerator.CreateForRSA(issuerKey, RSASignaturePadding.Pkcs1);
        using var certificate = request.Create(new X500DistinguishedName($"CN={issuer}"), generator, Start, Start.AddYears(years), RandomNumberGenerator.GetBytes(8));
        return certificate.RawData;
    }
}
