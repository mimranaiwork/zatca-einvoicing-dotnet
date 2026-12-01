using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.X509;

namespace Zatca.EInvoicing.Signing;

/// <summary>
/// A cryptographic stamp identifier (CSID) certificate issued by ZATCA, or a test certificate.
/// Uses BouncyCastle so secp256k1 works on Windows, Linux and macOS alike.
/// </summary>
public sealed class ZatcaCertificate
{
    private ZatcaCertificate(byte[] der)
    {
        Der = der;
        Certificate = new X509CertificateParser().ReadCertificate(der)
            ?? throw new FormatException("Data is not an X.509 certificate.");
        Base64 = Convert.ToBase64String(der);
    }

    /// <summary>DER bytes of the certificate.</summary>
    public byte[] Der { get; }

    /// <summary>Base64 of the DER bytes, as written in ds:X509Certificate.</summary>
    public string Base64 { get; }

    public X509Certificate Certificate { get; }

    /// <summary>
    /// Certificate digest as ZATCA computes it: SHA-256 over the base64 certificate text,
    /// hex encoded (lowercase), then base64 encoded.
    /// </summary>
    public string Hash => Convert.ToBase64String(Encoding.UTF8.GetBytes(
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Base64))).ToLowerInvariant()));

    /// <summary>Issuer name in the "CN=..., DC=..." order used by ZATCA's samples.</summary>
    public string IssuerName
    {
        get
        {
            var name = Certificate.IssuerDN;
            var oids = name.GetOidList();
            var values = name.GetValueList();
            var parts = new List<string>();
            for (var i = oids.Count - 1; i >= 0; i--)
            {
                var key = X509Name.DefaultSymbols.TryGetValue(oids[i], out var sym) ? sym : oids[i].Id;
                parts.Add($"{key}={values[i]}");
            }
            return string.Join(", ", parts);
        }
    }

    /// <summary>Serial number as a decimal string.</summary>
    public string SerialNumber => new BigInteger(Certificate.SerialNumber.ToByteArrayUnsigned(), isUnsigned: true, isBigEndian: true).ToString();

    /// <summary>DER SubjectPublicKeyInfo, used in QR tag 8.</summary>
    public byte[] PublicKeyDer => Certificate.CertificateStructure.SubjectPublicKeyInfo.GetEncoded(Asn1Encodable.Der);

    /// <summary>The certificate's own signature value, used in QR tag 9.</summary>
    public byte[] SignatureBytes => Certificate.GetSignature();

    /// <summary>
    /// Loads a certificate from PEM, from base64 DER (as in the ZATCA SDK's cert.pem body),
    /// or from a ZATCA <c>binarySecurityToken</c> (base64 of the base64 certificate).
    /// </summary>
    public static ZatcaCertificate Load(string text)
    {
        var body = text
            .Replace("-----BEGIN CERTIFICATE-----", "")
            .Replace("-----END CERTIFICATE-----", "");
        body = new string(body.Where(c => !char.IsWhiteSpace(c)).ToArray());

        var bytes = Convert.FromBase64String(body);
        if (bytes.Length > 0 && bytes[0] == 0x30)
        {
            return new ZatcaCertificate(bytes);
        }

        // binarySecurityToken: decode once more.
        var inner = Encoding.ASCII.GetString(bytes);
        return new ZatcaCertificate(Convert.FromBase64String(inner));
    }

    public static ZatcaCertificate FromDer(byte[] der) => new(der);
}
