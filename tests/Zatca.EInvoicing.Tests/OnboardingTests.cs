using System.Text;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Pkcs;
using Zatca.EInvoicing.Api;
using Zatca.EInvoicing.Onboarding;

namespace Zatca.EInvoicing.Tests;

public class OnboardingTests
{
    private static CsrOptions Options => new()
    {
        CommonName = "TST-886431145-399999999900003",
        SolutionName = "TST",
        Model = "TST",
        SerialNumber = "ed22f1d8-e6a2-1118-9b58-d9a8f11e445f",
        VatNumber = "399999999900003",
        OrganizationUnit = "Riyadh Branch",
        OrganizationName = "Maximum Speed Tech Supply LTD",
        Location = "RRRD2929",
        Industry = "Supply activities",
    };

    [Fact]
    public void Csr_contains_zatca_extensions_and_verifies()
    {
        var result = CsrGenerator.Generate(Options);
        var pemBody = string.Concat(result.CsrPem.Split('\n').Where(l => !l.StartsWith("-----")));
        var csr = new Pkcs10CertificationRequest(Convert.FromBase64String(pemBody));

        Assert.True(csr.Verify());
        var subject = csr.GetCertificationRequestInfo().Subject.ToString();
        Assert.Contains("CN=TST-886431145-399999999900003", subject);
        Assert.Contains("C=SA", subject);

        var ext = csr.GetRequestedExtensions();
        var template = ext.GetExtension(new DerObjectIdentifier("1.3.6.1.4.1.311.20.2"));
        Assert.Equal("TSTZATCA-Code-Signing", ((DerPrintableString)template.GetParsedValue()).GetString());

        var san = GeneralNames.GetInstance(ext.GetExtension(X509Extensions.SubjectAlternativeName).GetParsedValue());
        var dirName = X509Name.GetInstance(san.GetNames()[0].Name).ToString();
        Assert.StartsWith("SURNAME=", dirName);
        Assert.Contains("1-TST|2-TST|3-ed22f1d8-e6a2-1118-9b58-d9a8f11e445f", dirName);
        Assert.Contains("399999999900003", dirName);
        Assert.Contains("1100", dirName);

        // '|' is not a valid PrintableString character, so the serial number must be a UTF8String.
        var sanSeq = (Asn1Sequence)X509Name.GetInstance(san.GetNames()[0].Name).ToAsn1Object();
        foreach (Asn1Set rdn in sanSeq)
        {
            var value = ((Asn1Sequence)rdn[0])[1];
            Assert.IsType<DerUtf8String>(value);
        }

        // The API wants base64 of the PEM text.
        Assert.Equal(result.CsrPem, Encoding.UTF8.GetString(Convert.FromBase64String(result.CsrBase64)));
    }

    [Theory]
    [InlineData(ZatcaEnvironment.Sandbox, "TSTZATCA-Code-Signing")]
    [InlineData(ZatcaEnvironment.Simulation, "PREZATCA-Code-Signing")]
    [InlineData(ZatcaEnvironment.Production, "ZATCA-Code-Signing")]
    public void Template_name_per_environment(ZatcaEnvironment env, string expected) =>
        Assert.Equal(expected, CsrGenerator.TemplateName(env));
}
