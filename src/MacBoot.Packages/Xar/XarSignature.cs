using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace MacBoot.Packages.Xar;

/// <summary>The signature stored in a package, and the certificates it came with: signer first, root last.</summary>
internal sealed record XarSignature(byte[] Value, IReadOnlyList<byte[]> Certificates);

/// <summary>
/// Decides whether Apple's software update service signed a package.
/// The chain is checked here rather than by Windows for three reasons: only one root may be trusted, whatever the PC
/// trusts; nothing may be looked up online; and Apple's certificates for old installers have expired, which doesn't
/// make the files any less Apple's.
/// </summary>
internal sealed class PackageTrust
{
    private readonly byte[] _rootFingerprint;

    /// <summary>For tests, which sign their own packages with a throwaway root.</summary>
    internal PackageTrust(byte[] rootFingerprint) => _rootFingerprint = rootFingerprint;

    /// <summary>SHA-256 of "Apple Root CA", as listed at https://www.apple.com/certificateauthority/.</summary>
    public static PackageTrust Apple { get; } = new(Convert.FromHexString("B0B1730ECBC7FF4505142C49F1295E6EDA6BCAED7E2C68C5BE91B5A11001F024"));

    public bool IsSignedByApple(XarArchive archive)
    {
        if (archive.Signature is not { Certificates.Count: 3 } signature)
        {
            return false;
        }

        try
        {
            var chain = signature.Certificates.Select(X509CertificateLoader.LoadCertificate).ToList();
            try
            {
                // Apple's root also signs outside developers through other authorities, so the middle certificate matters.
                return SHA256.HashData(signature.Certificates[2]).AsSpan().SequenceEqual(_rootFingerprint)
                    && CommonName(chain[1]) == "Apple Software Update Certification Authority"
                    && CommonName(chain[0]) == "Software Update"
                    && IsAuthority(chain[1]) && IsAuthority(chain[2])
                    && WasIssuedBy(signature.Certificates[1], chain[2])
                    && WasIssuedBy(signature.Certificates[0], chain[1])
                    && VerifyHash(chain[0], archive.TocHash, signature.Value, archive.TocAlgorithm);
            }
            finally
            {
                chain.ForEach(certificate => certificate.Dispose());
            }
        }
        catch (Exception error) when (error is CryptographicException or AsnContentException)
        {
            return false;
        }
    }

    private static string CommonName(X509Certificate2 certificate) => certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

    private static bool IsAuthority(X509Certificate2 certificate) =>
        certificate.Extensions.OfType<X509BasicConstraintsExtension>().Any(extension => extension.CertificateAuthority);

    private static bool WasIssuedBy(byte[] certificate, X509Certificate2 issuer)
    {
        // Certificate ::= SEQUENCE { the signed part, the algorithm, the signature }  (RFC 5280, section 4.1)
        var fields = new AsnReader(certificate, AsnEncodingRules.DER).ReadSequence();
        var signedPart = fields.ReadEncodedValue();
        var algorithm = fields.ReadSequence().ReadObjectIdentifier() switch
        {
            "1.2.840.113549.1.1.5" => HashAlgorithmName.SHA1,
            "1.2.840.113549.1.1.11" => HashAlgorithmName.SHA256,
            "1.2.840.113549.1.1.12" => HashAlgorithmName.SHA384,
            "1.2.840.113549.1.1.13" => HashAlgorithmName.SHA512,
            _ => default,
        };
        return algorithm != default
            && VerifyHash(issuer, CryptographicOperations.HashData(algorithm, signedPart.Span), fields.ReadBitString(out _), algorithm);
    }

    private static bool VerifyHash(X509Certificate2 signer, byte[] hash, byte[] signature, HashAlgorithmName algorithm)
    {
        using var key = signer.GetRSAPublicKey();
        return key is not null && key.VerifyHash(hash, signature, algorithm, RSASignaturePadding.Pkcs1);
    }
}
