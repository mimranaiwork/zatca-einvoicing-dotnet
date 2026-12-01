using System.Text;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Pkcs;
using Zatca.EInvoicing.Api;
using Zatca.EInvoicing.Signing;

namespace Zatca.EInvoicing.Onboarding;

/// <summary>Details of the EGS (e-invoice generation solution) unit being onboarded.</summary>
public sealed record CsrOptions
{
    /// <summary>Common name, e.g. a unique name for the EGS unit.</summary>
    public required string CommonName { get; init; }

    /// <summary>
    /// Solution provider name, model or version, and the unit's serial number. ZATCA expects them in the
    /// SAN as "SN=1-x|2-y|3-z", where SN is OpenSSL's short name for the surname attribute (2.5.4.4),
    /// not serialNumber (2.5.4.5). A CSR using serialNumber is rejected with "Invalid Request".
    /// </summary>
    public required string SolutionName { get; init; }

    public required string Model { get; init; }

    public required string SerialNumber { get; init; }

    /// <summary>15 digit VAT number of the taxpayer.</summary>
    public required string VatNumber { get; init; }

    /// <summary>Organization unit: the branch name, or for VAT groups the 10 digit TIN.</summary>
    public required string OrganizationUnit { get; init; }

    public required string OrganizationName { get; init; }

    public string CountryCode { get; init; } = "SA";

    /// <summary>
    /// Four digit invoice type flags: T (standard), S (simplified), and two reserved digits.
    /// "1100" allows both standard and simplified invoices.
    /// </summary>
    public string InvoiceTypes { get; init; } = "1100";

    /// <summary>Branch location (registeredAddress).</summary>
    public required string Location { get; init; }

    /// <summary>Business category / industry (businessCategory).</summary>
    public required string Industry { get; init; }

    public ZatcaEnvironment Environment { get; init; } = ZatcaEnvironment.Sandbox;
}

/// <summary>A CSR together with the private key it was made from.</summary>
public sealed record CsrResult(string CsrPem, string PrivateKeyPem, ECPrivateKeyParameters PrivateKey)
{
    /// <summary>The CSR as the compliance API expects it: base64 of the PEM text.</summary>
    public string CsrBase64 => Convert.ToBase64String(Encoding.UTF8.GetBytes(CsrPem));
}

/// <summary>
/// Builds the certificate signing request ZATCA needs to issue a compliance CSID,
/// with the certificate template extension and the SAN directory name ZATCA validates.
/// </summary>
public static class CsrGenerator
{
    private static readonly DerObjectIdentifier CertificateTemplateName = new("1.3.6.1.4.1.311.20.2");
    private static readonly DerObjectIdentifier Uid = new("0.9.2342.19200300.100.1.1");

    // BouncyCastle encodes serialNumber as PrintableString by default, but ZATCA's
    // "1-x|2-y|3-z" value contains '|', which PrintableString does not allow. ZATCA rejects
    // such a CSR with "Invalid Request". Encode every value as UTF8String (as OpenSSL does),
    // except the country code, which must be a PrintableString.
    private static readonly X509NameEntryConverter Utf8Converter = new Utf8NameEntryConverter();

    private sealed class Utf8NameEntryConverter : X509NameEntryConverter
    {
        public override Asn1Object GetConvertedValue(DerObjectIdentifier oid, string value) =>
            oid.Equals(X509Name.C) ? new DerPrintableString(value) : new DerUtf8String(value);
    }

    public static CsrResult Generate(CsrOptions options)
    {
        var keys = EcKeys.Generate();
        return Generate(options, keys);
    }

    public static CsrResult Generate(CsrOptions options, AsymmetricCipherKeyPair keys)
    {
        var subject = new X509Name(
            new[] { X509Name.C, X509Name.OU, X509Name.O, X509Name.CN },
            new[] { options.CountryCode, options.OrganizationUnit, options.OrganizationName, options.CommonName },
            Utf8Converter);

        var sanName = new X509Name(
            new[] { X509Name.Surname, Uid, X509Name.T, new DerObjectIdentifier("2.5.4.26"), X509Name.BusinessCategory },
            new[]
            {
                $"1-{options.SolutionName}|2-{options.Model}|3-{options.SerialNumber}",
                options.VatNumber,
                options.InvoiceTypes,
                options.Location,
                options.Industry,
            },
            Utf8Converter);

        var extensions = new X509ExtensionsGenerator();
        extensions.AddExtension(CertificateTemplateName, false, new DerPrintableString(TemplateName(options.Environment)));
        extensions.AddExtension(X509Extensions.SubjectAlternativeName, false,
            new GeneralNames(new GeneralName(GeneralName.DirectoryName, sanName)));

        var attributes = new DerSet(new AttributePkcs(
            PkcsObjectIdentifiers.Pkcs9AtExtensionRequest,
            new DerSet(extensions.Generate())));

        var signer = new Asn1SignatureFactory("SHA256WITHECDSA", keys.Private);
        var csr = new Pkcs10CertificationRequest(signer, subject, keys.Public, attributes);

        var csrPem = "-----BEGIN CERTIFICATE REQUEST-----\n" +
                     EcKeys.Wrap(Convert.ToBase64String(csr.GetEncoded())) +
                     "-----END CERTIFICATE REQUEST-----\n";

        var priv = (ECPrivateKeyParameters)keys.Private;
        return new CsrResult(csrPem, EcKeys.ToPem(keys.Private), priv);
    }

    /// <summary>Certificate template name ZATCA expects for each environment.</summary>
    public static string TemplateName(ZatcaEnvironment env) => env switch
    {
        ZatcaEnvironment.Sandbox => "TSTZATCA-Code-Signing",
        ZatcaEnvironment.Simulation => "PREZATCA-Code-Signing",
        _ => "ZATCA-Code-Signing",
    };
}
