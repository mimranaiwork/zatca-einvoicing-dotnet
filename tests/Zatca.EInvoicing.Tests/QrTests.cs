using Zatca.EInvoicing.Qr;

namespace Zatca.EInvoicing.Tests;

public class QrTests
{
    [Fact]
    public void Encodes_phase1_fields_as_tlv()
    {
        // Known vector from ZATCA's Phase 1 QR guideline.
        var qr = ZatcaQr.Encode(new QrData
        {
            SellerName = "Bobs Records",
            VatNumber = "310122393500003",
            Timestamp = "2022-04-25T15:30:00Z",
            TotalWithVat = "1000.00",
            VatTotal = "150.00",
        });

        Assert.Equal(
            "AQxCb2JzIFJlY29yZHMCDzMxMDEyMjM5MzUwMDAwMwMUMjAyMi0wNC0yNVQxNTozMDowMFoEBzEwMDAuMDAFBjE1MC4wMA==",
            qr);
    }

    [Fact]
    public void Round_trips_arabic_and_binary_tags()
    {
        var data = new QrData
        {
            SellerName = "شركة توريد التكنولوجيا",
            VatNumber = "399999999900003",
            Timestamp = "2026-12-01T09:30:00",
            TotalWithVat = "231.15",
            VatTotal = "30.15",
            InvoiceHash = "abc=",
            Signature = "sig=",
            PublicKey = [1, 2, 3],
            CertificateSignature = [4, 5],
        };

        var decoded = ZatcaQr.Decode(ZatcaQr.Encode(data));

        Assert.Equal(data.SellerName, decoded.SellerName);
        Assert.Equal(data.InvoiceHash, decoded.InvoiceHash);
        Assert.Equal(data.PublicKey, decoded.PublicKey);
        Assert.Equal(data.CertificateSignature, decoded.CertificateSignature);
    }
}
