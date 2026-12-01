using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;
using Zatca.EInvoicing.Models;
using Zatca.EInvoicing.Qr;
using Zatca.EInvoicing.Xml;

namespace Zatca.EInvoicing.Signing;

/// <summary>A stamped invoice, ready to report, clear, or share with the buyer.</summary>
public sealed record SignedInvoice(
    Guid Uuid,
    string Xml,
    string InvoiceHash,
    string Signature,
    string Qr)
{
    /// <summary>The XML as base64 (UTF-8), as the ZATCA APIs expect in the <c>invoice</c> field.</summary>
    public string XmlBase64 => Convert.ToBase64String(Encoding.UTF8.GetBytes(Xml));
}

/// <summary>
/// Applies the ZATCA cryptographic stamp: invoice hash, ECDSA (secp256k1, SHA-256) signature,
/// XAdES signed properties, the UBL signature extension and the Phase 2 QR code.
/// </summary>
public sealed class InvoiceSigner(ZatcaCertificate certificate, ECPrivateKeyParameters privateKey)
{
    private const string Ds = "http://www.w3.org/2000/09/xmldsig#";

    public ZatcaCertificate Certificate { get; } = certificate;

    public static InvoiceSigner FromPem(string certificate, string privateKey) =>
        new(ZatcaCertificate.Load(certificate), EcKeys.LoadPrivateKey(privateKey));

    /// <summary>Builds the UBL XML for <paramref name="invoice"/> and stamps it.</summary>
    public SignedInvoice Sign(Invoice invoice, DateTime? signingTime = null) =>
        SignXml(UblInvoiceWriter.Write(invoice), signingTime);

    /// <summary>
    /// Stamps XML produced by <see cref="UblInvoiceWriter"/> (it must still contain the signing placeholders).
    /// </summary>
    public SignedInvoice SignXml(string unsignedXml, DateTime? signingTime = null)
    {
        if (!unsignedXml.Contains(UblInvoiceWriter.ExtensionsPlaceholder, StringComparison.Ordinal) ||
            !unsignedXml.Contains(UblInvoiceWriter.QrPlaceholder, StringComparison.Ordinal))
        {
            throw new ArgumentException("XML was not produced by UblInvoiceWriter or is already signed.", nameof(unsignedXml));
        }

        // 1. Invoice hash. The placeholders sit inside elements the hash excludes, so the hash
        //    of the unsigned XML equals the hash of the final signed XML.
        var hashBytes = InvoiceHasher.HashBytes(unsignedXml);
        var invoiceHash = Convert.ToBase64String(hashBytes);

        // 2. Signature over the hash.
        var signature = Convert.ToBase64String(SignBytes(hashBytes));

        // 3. Signed properties and their digest.
        var time = (signingTime ?? DateTime.UtcNow).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        var signedPropsHash = SignedPropertiesHash(time);

        // 4. QR code built from the invoice values.
        var doc = InvoiceHasher.Load(unsignedXml);
        var qr = BuildQr(doc, invoiceHash, signature);

        // 5. Fill the placeholders.
        var extension = BuildExtension(invoiceHash, signedPropsHash, signature, time);
        var xml = unsignedXml
            .Replace(UblInvoiceWriter.ExtensionsPlaceholder, extension)
            .Replace(UblInvoiceWriter.QrPlaceholder, qr);

        var uuid = Guid.Parse(doc.DocumentElement!.SelectSingleNode("cbc:UUID", InvoiceHasher.Namespaces(doc))!.InnerText);
        return new SignedInvoice(uuid, xml, invoiceHash, signature, qr);
    }

    private byte[] SignBytes(byte[] data)
    {
        var signer = SignerUtilities.GetSigner("SHA-256withECDSA");
        signer.Init(true, privateKey);
        signer.BlockUpdate(data, 0, data.Length);
        return signer.GenerateSignature(); // DER encoded
    }

    private string BuildQr(XmlDocument doc, string invoiceHash, string signature)
    {
        var ns = InvoiceHasher.Namespaces(doc);
        var root = doc.DocumentElement!;
        string Val(string xpath) => root.SelectSingleNode(xpath, ns)?.InnerText.Trim() ?? "";

        var isSimplified = Val("cbc:InvoiceTypeCode/@name").StartsWith("02", StringComparison.Ordinal);

        return ZatcaQr.Encode(new QrData
        {
            SellerName = Val("cac:AccountingSupplierParty/cac:Party/cac:PartyLegalEntity/cbc:RegistrationName"),
            VatNumber = Val("cac:AccountingSupplierParty/cac:Party/cac:PartyTaxScheme/cbc:CompanyID"),
            Timestamp = $"{Val("cbc:IssueDate")}T{Val("cbc:IssueTime")}",
            TotalWithVat = Val("cac:LegalMonetaryTotal/cbc:TaxInclusiveAmount"),
            VatTotal = Val("cac:TaxTotal[1]/cbc:TaxAmount"),
            InvoiceHash = invoiceHash,
            Signature = signature,
            PublicKey = Certificate.PublicKeyDer,
            CertificateSignature = isSimplified ? Certificate.SignatureBytes : null,
        });
    }

    /// <summary>
    /// The signed properties exactly as ZATCA's validator serializes them when it recomputes
    /// the digest: each ds element carries its own namespace declaration, and the indentation
    /// matches the whitespace written into the document by <see cref="BuildExtension"/>.
    /// </summary>
    internal string SignedPropertiesForDigest(string signingTime) =>
        SignedProperties(signingTime, declareDs: true);

    internal string SignedPropertiesHash(string signingTime)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(SignedPropertiesForDigest(signingTime)));
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(Convert.ToHexString(digest).ToLowerInvariant()));
    }

    private string SignedProperties(string signingTime, bool declareDs)
    {
        var dsNs = declareDs ? $" xmlns:ds=\"{Ds}\"" : "";
        var xadesNs = declareDs ? " xmlns:xades=\"http://uri.etsi.org/01903/v1.3.2#\"" : "";
        string I(int n) => new(' ', n);
        var sb = new StringBuilder();
        sb.Append($"<xades:SignedProperties{xadesNs} Id=\"xadesSignedProperties\">\n");
        sb.Append($"{I(36)}<xades:SignedSignatureProperties>\n");
        sb.Append($"{I(40)}<xades:SigningTime>{signingTime}</xades:SigningTime>\n");
        sb.Append($"{I(40)}<xades:SigningCertificate>\n");
        sb.Append($"{I(44)}<xades:Cert>\n");
        sb.Append($"{I(48)}<xades:CertDigest>\n");
        sb.Append($"{I(52)}<ds:DigestMethod{dsNs} Algorithm=\"http://www.w3.org/2001/04/xmlenc#sha256\"/>\n");
        sb.Append($"{I(52)}<ds:DigestValue{dsNs}>{Certificate.Hash}</ds:DigestValue>\n");
        sb.Append($"{I(48)}</xades:CertDigest>\n");
        sb.Append($"{I(48)}<xades:IssuerSerial>\n");
        sb.Append($"{I(52)}<ds:X509IssuerName{dsNs}>{EscapeText(Certificate.IssuerName)}</ds:X509IssuerName>\n");
        sb.Append($"{I(52)}<ds:X509SerialNumber{dsNs}>{Certificate.SerialNumber}</ds:X509SerialNumber>\n");
        sb.Append($"{I(48)}</xades:IssuerSerial>\n");
        sb.Append($"{I(44)}</xades:Cert>\n");
        sb.Append($"{I(40)}</xades:SigningCertificate>\n");
        sb.Append($"{I(36)}</xades:SignedSignatureProperties>\n");
        sb.Append($"{I(32)}</xades:SignedProperties>");
        return sb.ToString();
    }

    private static string EscapeText(string value) =>
        value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private string BuildExtension(string invoiceHash, string signedPropsHash, string signature, string signingTime)
    {
        string I(int n) => new(' ', n);
        var sb = new StringBuilder();
        sb.Append('\n');
        sb.Append($"{I(8)}<ext:UBLExtension>\n");
        sb.Append($"{I(12)}<ext:ExtensionURI>urn:oasis:names:specification:ubl:dsig:enveloped:xades</ext:ExtensionURI>\n");
        sb.Append($"{I(12)}<ext:ExtensionContent>\n");
        sb.Append($"{I(16)}<sig:UBLDocumentSignatures xmlns:sig=\"urn:oasis:names:specification:ubl:schema:xsd:CommonSignatureComponents-2\" xmlns:sac=\"urn:oasis:names:specification:ubl:schema:xsd:SignatureAggregateComponents-2\" xmlns:sbc=\"urn:oasis:names:specification:ubl:schema:xsd:SignatureBasicComponents-2\">\n");
        sb.Append($"{I(20)}<sac:SignatureInformation>\n");
        sb.Append($"{I(24)}<cbc:ID>urn:oasis:names:specification:ubl:signature:1</cbc:ID>\n");
        sb.Append($"{I(24)}<sbc:ReferencedSignatureID>urn:oasis:names:specification:ubl:signature:Invoice</sbc:ReferencedSignatureID>\n");
        sb.Append($"{I(24)}<ds:Signature xmlns:ds=\"{Ds}\" Id=\"signature\">\n");
        sb.Append($"{I(28)}<ds:SignedInfo>\n");
        sb.Append($"{I(32)}<ds:CanonicalizationMethod Algorithm=\"http://www.w3.org/2006/12/xml-c14n11\"/>\n");
        sb.Append($"{I(32)}<ds:SignatureMethod Algorithm=\"http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256\"/>\n");
        sb.Append($"{I(32)}<ds:Reference Id=\"invoiceSignedData\" URI=\"\">\n");
        sb.Append($"{I(36)}<ds:Transforms>\n");
        foreach (var xpath in new[]
                 {
                     "not(//ancestor-or-self::ext:UBLExtensions)",
                     "not(//ancestor-or-self::cac:Signature)",
                     "not(//ancestor-or-self::cac:AdditionalDocumentReference[cbc:ID='QR'])",
                 })
        {
            sb.Append($"{I(40)}<ds:Transform Algorithm=\"http://www.w3.org/TR/1999/REC-xpath-19991116\">\n");
            sb.Append($"{I(44)}<ds:XPath>{xpath}</ds:XPath>\n");
            sb.Append($"{I(40)}</ds:Transform>\n");
        }
        sb.Append($"{I(40)}<ds:Transform Algorithm=\"http://www.w3.org/2006/12/xml-c14n11\"/>\n");
        sb.Append($"{I(36)}</ds:Transforms>\n");
        sb.Append($"{I(36)}<ds:DigestMethod Algorithm=\"http://www.w3.org/2001/04/xmlenc#sha256\"/>\n");
        sb.Append($"{I(36)}<ds:DigestValue>{invoiceHash}</ds:DigestValue>\n");
        sb.Append($"{I(32)}</ds:Reference>\n");
        sb.Append($"{I(32)}<ds:Reference Type=\"http://www.w3.org/2000/09/xmldsig#SignatureProperties\" URI=\"#xadesSignedProperties\">\n");
        sb.Append($"{I(36)}<ds:DigestMethod Algorithm=\"http://www.w3.org/2001/04/xmlenc#sha256\"/>\n");
        sb.Append($"{I(36)}<ds:DigestValue>{signedPropsHash}</ds:DigestValue>\n");
        sb.Append($"{I(32)}</ds:Reference>\n");
        sb.Append($"{I(28)}</ds:SignedInfo>\n");
        sb.Append($"{I(28)}<ds:SignatureValue>{signature}</ds:SignatureValue>\n");
        sb.Append($"{I(28)}<ds:KeyInfo>\n");
        sb.Append($"{I(32)}<ds:X509Data>\n");
        sb.Append($"{I(36)}<ds:X509Certificate>{Certificate.Base64}</ds:X509Certificate>\n");
        sb.Append($"{I(32)}</ds:X509Data>\n");
        sb.Append($"{I(28)}</ds:KeyInfo>\n");
        sb.Append($"{I(28)}<ds:Object>\n");
        sb.Append($"{I(28)}<xades:QualifyingProperties xmlns:xades=\"http://uri.etsi.org/01903/v1.3.2#\" Target=\"signature\">\n");
        sb.Append($"{I(32)}{SignedProperties(signingTime, declareDs: false)}\n");
        sb.Append($"{I(28)}</xades:QualifyingProperties>\n");
        sb.Append($"{I(28)}</ds:Object>\n");
        sb.Append($"{I(24)}</ds:Signature>\n");
        sb.Append($"{I(20)}</sac:SignatureInformation>\n");
        sb.Append($"{I(16)}</sig:UBLDocumentSignatures>\n");
        sb.Append($"{I(12)}</ext:ExtensionContent>\n");
        sb.Append($"{I(8)}</ext:UBLExtension>\n");
        sb.Append(I(4));
        return sb.ToString();
    }
}
