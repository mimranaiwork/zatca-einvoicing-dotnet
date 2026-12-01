using Zatca.EInvoicing.Models;

namespace Zatca.EInvoicing.Tests;

public class TotalsTests
{
    [Fact]
    public void Calculates_line_and_document_totals()
    {
        var t = InvoiceTotals.Calculate(SampleInvoices.Simplified());

        Assert.Equal(99m, t.Lines[0].NetAmount);
        Assert.Equal(14.85m, t.Lines[0].VatAmount);
        Assert.Equal(102m, t.Lines[1].NetAmount);
        Assert.Equal(201m, t.LineExtensionAmount);
        Assert.Equal(30.15m, t.VatAmount);
        Assert.Equal(231.15m, t.TaxInclusiveAmount);
        Assert.Equal(231.15m, t.PayableAmount);
    }

    [Fact]
    public void Groups_vat_by_category()
    {
        var invoice = SampleInvoices.Simplified() with
        {
            Lines =
            [
                new InvoiceLine { Name = "Taxed", Quantity = 1, UnitPrice = 100m },
                new InvoiceLine
                {
                    Name = "Export service", Quantity = 1, UnitPrice = 50m, VatCategory = VatCategory.Z,
                    ExemptionReasonCode = "VATEX-SA-32", ExemptionReason = "Export of goods",
                },
            ],
        };

        var t = InvoiceTotals.Calculate(invoice);

        Assert.Equal(2, t.Subtotals.Count);
        var s = Assert.Single(t.Subtotals, x => x.Category == VatCategory.S);
        Assert.Equal(15m, s.VatAmount);
        var z = Assert.Single(t.Subtotals, x => x.Category == VatCategory.Z);
        Assert.Equal(0m, z.Rate);
        Assert.Equal(165m, t.TaxInclusiveAmount);
    }

    [Fact]
    public void Validator_rejects_common_mistakes()
    {
        var bad = SampleInvoices.Standard() with
        {
            Buyer = null,
            Seller = SampleInvoices.Seller with { VatNumber = "12345" },
            Counter = 0,
        };

        var errors = InvoiceValidator.Validate(bad);

        Assert.Contains(errors, e => e.Contains("buyer"));
        Assert.Contains(errors, e => e.Contains("VAT number must be 15 digits"));
        Assert.Contains(errors, e => e.Contains("counter"));
        Assert.Throws<InvoiceValidationException>(() => Xml.UblInvoiceWriter.Write(bad));
    }

    [Fact]
    public void Credit_note_needs_reference_and_reason()
    {
        var note = SampleInvoices.Simplified() with { Type = DocumentType.CreditNote };
        var errors = InvoiceValidator.Validate(note);
        Assert.Contains(errors, e => e.Contains("BR-KSA-56"));
        Assert.Contains(errors, e => e.Contains("BR-KSA-17"));
    }
}
