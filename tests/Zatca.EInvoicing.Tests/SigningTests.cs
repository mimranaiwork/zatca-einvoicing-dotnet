using Zatca.EInvoicing.Models;
using Zatca.EInvoicing.Qr;
using Zatca.EInvoicing.Signing;
using Zatca.EInvoicing.Xml;

namespace Zatca.EInvoicing.Tests;

public class SigningTests
{
    private static readonly (ZatcaCertificate Cert, Org.BouncyCastle.Crypto.Parameters.ECPrivateKeyParameters Key) Test = TestCertificate.Create();

    private static InvoiceSigner Signer => new(Test.Cert, Test.Key);

    [Fact]
    public void Signed_invoice_verifies()
    {
        var signed = Signer.Sign(SampleInvoices.Simplified(), new DateTime(2026, 12, 1, 6, 30, 0));

        var result = SignatureVerifier.Verify(signed.Xml);

        Assert.True(result.IsValid, string.Join("\n", result.Errors));
        Assert.Equal(SampleInvoices.Simplified().Uuid, signed.Uuid);
        Assert.DoesNotContain("__ZATCA_", signed.Xml);
    }

    [Fact]
    public void Standard_invoice_verifies_and_qr_has_no_tag_9()
    {
        var signed = Signer.Sign(SampleInvoices.Standard());

        Assert.True(SignatureVerifier.Verify(signed.Xml).IsValid);
        Assert.False(ZatcaQr.DecodeRaw(signed.Qr).ContainsKey(9));
    }

    [Fact]
    public void Hash_ignores_signature_elements()
    {
        var unsigned = UblInvoiceWriter.Write(SampleInvoices.Simplified());
        var signed = Signer.SignXml(unsigned);

        Assert.Equal(InvoiceHasher.Hash(unsigned), InvoiceHasher.Hash(signed.Xml));
        Assert.Equal(signed.InvoiceHash, InvoiceHasher.Hash(signed.Xml));
    }

    [Fact]
    public void Hash_changes_when_content_changes()
    {
        var a = InvoiceHasher.Hash(UblInvoiceWriter.Write(SampleInvoices.Simplified(counter: 1)));
        var b = InvoiceHasher.Hash(UblInvoiceWriter.Write(SampleInvoices.Simplified(counter: 2)));
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Tampering_is_detected()
    {
        var signed = Signer.Sign(SampleInvoices.Simplified());
        var tampered = signed.Xml.Replace(">231.15<", ">131.15<");

        var result = SignatureVerifier.Verify(tampered);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("Invoice digest mismatch"));
    }

    [Fact]
    public void Qr_carries_invoice_values()
    {
        var signed = Signer.Sign(SampleInvoices.Simplified());
        var qr = ZatcaQr.Decode(signed.Qr);

        Assert.Equal("Maximum Speed Tech Supply LTD", qr.SellerName);
        Assert.Equal("399999999900003", qr.VatNumber);
        Assert.Equal("2026-12-01T09:30:00", qr.Timestamp);
        Assert.Equal("231.15", qr.TotalWithVat);
        Assert.Equal("30.15", qr.VatTotal);
        Assert.Equal(signed.InvoiceHash, qr.InvoiceHash);
        Assert.Equal(signed.Signature, qr.Signature);
        Assert.Equal(Test.Cert.SignatureBytes, qr.CertificateSignature);
    }

    [Fact]
    public void Chaining_uses_previous_hash()
    {
        var first = Signer.Sign(SampleInvoices.Simplified(counter: 1));
        var second = Signer.Sign(SampleInvoices.Simplified(counter: 2) with
        {
            Uuid = Guid.NewGuid(),
            PreviousInvoiceHash = first.InvoiceHash,
        });

        Assert.Contains(first.InvoiceHash, second.Xml);
        Assert.True(SignatureVerifier.Verify(second.Xml).IsValid);
    }

    [Fact]
    public void Certificate_hash_follows_zatca_quirk()
    {
        // base64( hex( sha256( base64 certificate text ) ) )
        var hex = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(Test.Cert.Base64))).ToLowerInvariant();
        Assert.Equal(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(hex)), Test.Cert.Hash);
        Assert.Equal("CN=Local-Test-CA, DC=zatca, DC=test", Test.Cert.IssuerName);
    }

    [Fact]
    public void Loads_certificate_from_pem_base64_and_security_token()
    {
        var b64 = Test.Cert.Base64;
        var pem = "-----BEGIN CERTIFICATE-----\n" + b64 + "\n-----END CERTIFICATE-----";
        var token = Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes(b64));

        Assert.Equal(b64, ZatcaCertificate.Load(pem).Base64);
        Assert.Equal(b64, ZatcaCertificate.Load(b64).Base64);
        Assert.Equal(b64, ZatcaCertificate.Load(token).Base64);
    }

    [Fact]
    public void Loads_private_key_in_all_common_formats()
    {
        var sec1 = EcKeys.ToPem(Test.Key);
        var pkcs8 = EcKeys.ToPkcs8Pem(Test.Key);
        var bare = string.Concat(sec1.Split('\n').Where(l => !l.StartsWith("-----")));

        foreach (var text in new[] { sec1, pkcs8, bare })
        {
            Assert.Equal(Test.Key.D, EcKeys.LoadPrivateKey(text).D);
        }
    }
}
