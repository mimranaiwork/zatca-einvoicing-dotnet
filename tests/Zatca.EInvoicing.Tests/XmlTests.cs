using System.Xml;
using Zatca.EInvoicing.Models;
using Zatca.EInvoicing.Xml;

namespace Zatca.EInvoicing.Tests;

public class XmlTests
{
    private static (XmlDocument Doc, XmlNamespaceManager Ns) Load(string xml)
    {
        var doc = new XmlDocument();
        doc.LoadXml(xml);
        var ns = new XmlNamespaceManager(doc.NameTable);
        ns.AddNamespace("i", UblInvoiceWriter.InvoiceNs);
        ns.AddNamespace("cac", UblInvoiceWriter.CacNs);
        ns.AddNamespace("cbc", UblInvoiceWriter.CbcNs);
        ns.AddNamespace("ext", UblInvoiceWriter.ExtNs);
        return (doc, ns);
    }

    [Fact]
    public void Writes_simplified_invoice_header()
    {
        var (doc, ns) = Load(UblInvoiceWriter.Write(SampleInvoices.Simplified(counter: 42)));
        string V(string x) => doc.SelectSingleNode(x, ns)!.InnerText;

        Assert.Equal("reporting:1.0", V("/i:Invoice/cbc:ProfileID"));
        Assert.Equal("388", V("/i:Invoice/cbc:InvoiceTypeCode"));
        Assert.Equal("0200000", V("/i:Invoice/cbc:InvoiceTypeCode/@name"));
        Assert.Equal("2026-12-01", V("/i:Invoice/cbc:IssueDate"));
        Assert.Equal("09:30:00", V("/i:Invoice/cbc:IssueTime"));
        Assert.Equal("42", V("/i:Invoice/cac:AdditionalDocumentReference[cbc:ID='ICV']/cbc:UUID"));
        Assert.Equal(Invoice.InitialPreviousInvoiceHash, V("/i:Invoice/cac:AdditionalDocumentReference[cbc:ID='PIH']//cbc:EmbeddedDocumentBinaryObject"));
        Assert.Equal("231.15", V("/i:Invoice/cac:LegalMonetaryTotal/cbc:PayableAmount"));
        Assert.Equal(2, doc.SelectNodes("/i:Invoice/cac:TaxTotal", ns)!.Count);
        Assert.Equal(2, doc.SelectNodes("/i:Invoice/cac:InvoiceLine", ns)!.Count);
        Assert.Null(doc.SelectSingleNode("/i:Invoice/cac:Delivery", ns));
    }

    [Fact]
    public void Standard_invoice_has_buyer_and_supply_date()
    {
        var (doc, ns) = Load(UblInvoiceWriter.Write(SampleInvoices.Standard()));
        Assert.Equal("0100000", doc.SelectSingleNode("/i:Invoice/cbc:InvoiceTypeCode/@name", ns)!.Value);
        Assert.Equal("399999999800003", doc.SelectSingleNode("/i:Invoice/cac:AccountingCustomerParty//cbc:CompanyID", ns)!.InnerText);
        Assert.Equal("2026-12-01", doc.SelectSingleNode("/i:Invoice/cac:Delivery/cbc:ActualDeliveryDate", ns)!.InnerText);
    }

    [Fact]
    public void Credit_note_has_billing_reference_and_reason()
    {
        var note = SampleInvoices.Simplified() with
        {
            Type = DocumentType.CreditNote,
            BillingReference = "SME00009",
            NoteReason = "Returned items",
        };

        var (doc, ns) = Load(UblInvoiceWriter.Write(note));

        Assert.Equal("381", doc.SelectSingleNode("/i:Invoice/cbc:InvoiceTypeCode", ns)!.InnerText);
        Assert.Equal("SME00009", doc.SelectSingleNode("/i:Invoice/cac:BillingReference/cac:InvoiceDocumentReference/cbc:ID", ns)!.InnerText);
        Assert.Equal("Returned items", doc.SelectSingleNode("/i:Invoice/cac:PaymentMeans/cbc:InstructionNote", ns)!.InnerText);
    }

    [Fact]
    public void Type_name_encodes_flags()
    {
        var inv = SampleInvoices.Simplified() with { Flags = InvoiceFlags.ThirdParty | InvoiceFlags.Summary };
        Assert.Equal("0210010", UblInvoiceWriter.InvoiceTypeName(inv));
    }
}
