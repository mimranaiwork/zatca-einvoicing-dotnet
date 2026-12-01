using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Org.BouncyCastle.Security;
using Zatca.EInvoicing.Qr;

namespace Zatca.EInvoicing.Signing;

/// <summary>Result of checking a stamped invoice.</summary>
public sealed record VerificationResult(IReadOnlyList<string> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Re-checks a stamped invoice locally: invoice digest, ECDSA signature, signed-properties digest,
/// certificate digest and the QR code. Useful in tests and before submitting to ZATCA.
/// </summary>
public static partial class SignatureVerifier
{
    public static VerificationResult Verify(string signedXml)
    {
        var errors = new List<string>();
        var doc = InvoiceHasher.Load(signedXml);
        var ns = InvoiceHasher.Namespaces(doc);
        var root = doc.DocumentElement!;

        string? Val(string xpath) => root.SelectSingleNode(xpath, ns)?.InnerText.Trim();

        const string sig = "ext:UBLExtensions/ext:UBLExtension/ext:ExtensionContent/*/*/ds:Signature";
        var digest = Val($"{sig}/ds:SignedInfo/ds:Reference[@Id='invoiceSignedData']/ds:DigestValue");
        var propsDigest = Val($"{sig}/ds:SignedInfo/ds:Reference[@URI='#xadesSignedProperties']/ds:DigestValue");
        var signatureValue = Val($"{sig}/ds:SignatureValue");
        var certText = Val($"{sig}/ds:KeyInfo/ds:X509Data/ds:X509Certificate");
        var certDigest = Val($"{sig}/ds:Object/xades:QualifyingProperties/xades:SignedProperties//xades:CertDigest/ds:DigestValue");
        var qr = Val("cac:AdditionalDocumentReference[cbc:ID='QR']/cac:Attachment/cbc:EmbeddedDocumentBinaryObject");

        if (digest is null || signatureValue is null || certText is null || propsDigest is null)
        {
            errors.Add("Signature extension is missing or incomplete.");
            return new VerificationResult(errors);
        }

        var hashBytes = InvoiceHasher.HashBytes(signedXml);
        var hash = Convert.ToBase64String(hashBytes);
        if (hash != digest) errors.Add($"Invoice digest mismatch: XML says {digest}, computed {hash}.");

        var cert = ZatcaCertificate.Load(certText);
        if (certDigest != cert.Hash) errors.Add("Certificate digest in signed properties does not match the certificate.");

        var verifier = SignerUtilities.GetSigner("SHA-256withECDSA");
        verifier.Init(false, cert.Certificate.GetPublicKey());
        verifier.BlockUpdate(hashBytes, 0, hashBytes.Length);
        if (!verifier.VerifySignature(Convert.FromBase64String(signatureValue)))
        {
            errors.Add("ECDSA signature does not verify against the certificate's public key.");
        }

        var props = root.SelectSingleNode($"{sig}/ds:Object/xades:QualifyingProperties/xades:SignedProperties", ns) as XmlElement;
        if (props is null)
        {
            errors.Add("xades:SignedProperties is missing.");
        }
        else
        {
            var computed = SignedPropertiesDigest(props);
            if (computed != propsDigest) errors.Add($"Signed properties digest mismatch: XML says {propsDigest}, computed {computed}.");
        }

        if (qr is null)
        {
            errors.Add("QR code is missing.");
        }
        else
        {
            var data = ZatcaQr.Decode(qr);
            if (data.InvoiceHash != hash) errors.Add("QR tag 6 (invoice hash) does not match the invoice.");
            if (data.Signature != signatureValue) errors.Add("QR tag 7 (signature) does not match the signature value.");
            if (data.PublicKey is null || !data.PublicKey.AsSpan().SequenceEqual(cert.PublicKeyDer)) errors.Add("QR tag 8 (public key) does not match the certificate.");
        }

        return new VerificationResult(errors);
    }

    /// <summary>
    /// Serializes SignedProperties the way ZATCA's validator does (namespace declared on each
    /// prefixed element, whitespace kept) and returns the ZATCA-style digest.
    /// </summary>
    internal static string SignedPropertiesDigest(XmlElement props)
    {
        // .NET places namespace declarations itself; drop them and re-add them where ZATCA has them.
        var text = NsDeclaration().Replace(props.OuterXml, "").Replace(" />", "/>");
        text = text.Replace("<xades:SignedProperties ", "<xades:SignedProperties xmlns:xades=\"http://uri.etsi.org/01903/v1.3.2#\" ");
        text = DsStartTag().Replace(text, m => $"<ds:{m.Groups[1].Value} xmlns:ds=\"http://www.w3.org/2000/09/xmldsig#\"");
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(Convert.ToHexString(digest).ToLowerInvariant()));
    }

    [GeneratedRegex(@" xmlns:(ds|xades)=""[^""]*""")]
    private static partial Regex NsDeclaration();

    [GeneratedRegex(@"<ds:(\w+)(?=[\s>/])")]
    private static partial Regex DsStartTag();
}
