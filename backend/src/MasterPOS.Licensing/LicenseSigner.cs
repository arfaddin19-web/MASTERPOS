using System.Security.Cryptography;
using System.Text;

namespace MasterPOS.Licensing;

/// <summary>RSA-2048 SHA-256 PKCS#1 v1.5 signing/verification shared by the
/// issuing tool (private key) and the API (public key only).</summary>
public static class LicenseSigner
{
    public const int KeySize = 2048;

    /// <summary>Produces a keypair. Returns the DER SubjectPublicKeyInfo as
    /// base64 (the string to put in License:PublicKey) and the PEM private
    /// key (kept by the issuer, never shipped).</summary>
    public static (string PublicKeyBase64, string PrivateKeyPem) GenerateKeyPair()
    {
        using var rsa = RSA.Create(KeySize);
        var spki = rsa.ExportSubjectPublicKeyInfo();
        var publicBase64 = Convert.ToBase64String(spki);
        var privatePem = rsa.ExportRSAPrivateKeyPem();
        return (publicBase64, privatePem);
    }

    /// <summary>Signs the canonical representation of a license with an RSA
    /// private key (PEM) and returns the signature as base64.</summary>
    public static string Sign(LicenseData data, string privateKeyPem)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKeyPem);
        var bytes = Encoding.UTF8.GetBytes(data.ToCanonicalString());
        var sig = rsa.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return Convert.ToBase64String(sig);
    }

    /// <summary>Verifies a signature against the DER SubjectPublicKeyInfo
    /// (base64). Returns false on any crypto error (bad key, bad sig).</summary>
    public static bool VerifySignature(string publicKeyBase64, LicenseData data, string signatureBase64)
    {
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64), out _);
            var bytes = Encoding.UTF8.GetBytes(data.ToCanonicalString());
            return rsa.VerifyData(bytes, Convert.FromBase64String(signatureBase64), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch (Exception)
        {
            return false;
        }
    }
}