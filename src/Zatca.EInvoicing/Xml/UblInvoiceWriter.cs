using System.Globalization;
using System.Text;
using System.Xml;
using Zatca.EInvoicing.Models;

namespace Zatca.EInvoicing.Xml;

/// <summary>
/// Serializes an <see cref="Invoice"/> to UBL 2.1 XML in the layout ZATCA expects.
/// The output contains two placeholders (the UBL signature extension and the QR value)
/// that <see cref="Signing.InvoiceSigner"/> fills in after hashing.
/// </summary>
public static class UblInvoiceWriter
{
    public const string InvoiceNs = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    public const string CacNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    public const string CbcNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    public const string ExtNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2";

    internal const string ExtensionsPlaceholder = "__ZATCA_UBL_EXTENSIONS__";
    internal const string QrPlaceholder = "__ZATCA_QR__";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Writes the unsigned invoice XML (with signing placeholders).</summary>
    public static string Write(Invoice invoice)
    {
        InvoiceValidator.EnsureValid(invoice);
        var totals = InvoiceTotals.Calculate(invoice);

        var sb = new StringBuilder();
        var settings = new XmlWriterSettings
        {
            Indent = true,
            IndentChars = "    ",
            NewLineChars = "\n",
            Encoding = new UTF8Encoding(false),
            OmitXmlDeclaration = true,
        };

        using (var w = XmlWriter.Create(sb, settings))
        {
            w.WriteStartElement("Invoice", InvoiceNs);
            w.WriteAttributeString("xmlns", "cac", null, CacNs);
            w.WriteAttributeString("xmlns", "cbc", null, CbcNs);
            w.WriteAttributeString("xmlns", "ext", null, ExtNs);

            w.WriteElementString("ext", "UBLExtensions", ExtNs, ExtensionsPlaceholder);
            Cbc(w, "ProfileID", "reporting:1.0");
            Cbc(w, "ID", invoice.Number);
            Cbc(w, "UUID", invoice.Uuid.ToString());
            Cbc(w, "IssueDate", invoice.IssuedAt.ToString("yyyy-MM-dd", Inv));
            Cbc(w, "IssueTime", invoice.IssuedAt.ToString("HH:mm:ss", Inv));

            w.WriteStartElement("cbc", "InvoiceTypeCode", CbcNs);
            w.WriteAttributeString("name", InvoiceTypeName(invoice));
            w.WriteString(((int)invoice.Type).ToString(Inv));
            w.WriteEndElement();

            if (!string.IsNullOrWhiteSpace(invoice.Note))
            {
                Cbc(w, "Note", invoice.Note);
            }

            Cbc(w, "DocumentCurrencyCode", invoice.Currency);
            Cbc(w, "TaxCurrencyCode", "SAR");

            if (invoice.Type != DocumentType.Invoice)
            {
                w.WriteStartElement("cac", "BillingReference", CacNs);
                w.WriteStartElement("cac", "InvoiceDocumentReference", CacNs);
                Cbc(w, "ID", invoice.BillingReference!);
                w.WriteEndElement();
                w.WriteEndElement();
            }

            // KSA-16 invoice counter value
            w.WriteStartElement("cac", "AdditionalDocumentReference", CacNs);
            Cbc(w, "ID", "ICV");
            Cbc(w, "UUID", invoice.Counter.ToString(Inv));
            w.WriteEndElement();

            // KSA-13 previous invoice hash
            WriteAttachmentReference(w, "PIH", invoice.PreviousInvoiceHash);

            // KSA-14 QR code
            WriteAttachmentReference(w, "QR", QrPlaceholder);

            w.WriteStartElement("cac", "Signature", CacNs);
            Cbc(w, "ID", "urn:oasis:names:specification:ubl:signature:Invoice");
            Cbc(w, "SignatureMethod", "urn:oasis:names:specification:ubl:dsig:enveloped:xades");
            w.WriteEndElement();

            w.WriteStartElement("cac", "AccountingSupplierParty", CacNs);
            WriteParty(w, invoice.Seller, isSeller: true);
            w.WriteEndElement();

            w.WriteStartElement("cac", "AccountingCustomerParty", CacNs);
            if (invoice.Buyer is not null)
            {
                WriteParty(w, invoice.Buyer, isSeller: false);
            }
            w.WriteEndElement();

            var supplyDate = invoice.SupplyDate ?? (invoice.Kind == InvoiceKind.Standard ? DateOnly.FromDateTime(invoice.IssuedAt) : null);
            if (supplyDate is not null)
            {
                w.WriteStartElement("cac", "Delivery", CacNs);
                Cbc(w, "ActualDeliveryDate", supplyDate.Value.ToString("yyyy-MM-dd", Inv));
                w.WriteEndElement();
            }

            w.WriteStartElement("cac", "PaymentMeans", CacNs);
            Cbc(w, "PaymentMeansCode", invoice.PaymentMeansCode);
            if (invoice.Type != DocumentType.Invoice)
            {
                Cbc(w, "InstructionNote", invoice.NoteReason!);
            }
            w.WriteEndElement();

            // Two TaxTotal elements: the first with the VAT total in the tax currency (KSA rule BR-KSA-EN16931-09),
            // the second with the per-category breakdown.
            w.WriteStartElement("cac", "TaxTotal", CacNs);
            Amount(w, "TaxAmount", totals.VatAmount, "SAR");
            w.WriteEndElement();

            w.WriteStartElement("cac", "TaxTotal", CacNs);
            Amount(w, "TaxAmount", totals.VatAmount, invoice.Currency);
            foreach (var sub in totals.Subtotals)
            {
                w.WriteStartElement("cac", "TaxSubtotal", CacNs);
                Amount(w, "TaxableAmount", sub.TaxableAmount, invoice.Currency);
                Amount(w, "TaxAmount", sub.VatAmount, invoice.Currency);
                w.WriteStartElement("cac", "TaxCategory", CacNs);
                w.WriteStartElement("cbc", "ID", CbcNs);
                w.WriteAttributeString("schemeID", "UN/ECE 5305");
                w.WriteAttributeString("schemeAgencyID", "6");
                w.WriteString(sub.Category.ToString());
                w.WriteEndElement();
                Cbc(w, "Percent", sub.Rate.ToString("0.00", Inv));
                if (sub.Category != VatCategory.S)
                {
                    Cbc(w, "TaxExemptionReasonCode", sub.ExemptionReasonCode!);
                    Cbc(w, "TaxExemptionReason", sub.ExemptionReason!);
                }
                w.WriteStartElement("cac", "TaxScheme", CacNs);
                w.WriteStartElement("cbc", "ID", CbcNs);
                w.WriteAttributeString("schemeID", "UN/ECE 5153");
                w.WriteAttributeString("schemeAgencyID", "6");
                w.WriteString("VAT");
                w.WriteEndElement();
                w.WriteEndElement(); // TaxScheme
                w.WriteEndElement(); // TaxCategory
                w.WriteEndElement(); // TaxSubtotal
            }
            w.WriteEndElement();

            w.WriteStartElement("cac", "LegalMonetaryTotal", CacNs);
            Amount(w, "LineExtensionAmount", totals.LineExtensionAmount, invoice.Currency);
            Amount(w, "TaxExclusiveAmount", totals.TaxExclusiveAmount, invoice.Currency);
            Amount(w, "TaxInclusiveAmount", totals.TaxInclusiveAmount, invoice.Currency);
            Amount(w, "AllowanceTotalAmount", 0m, invoice.Currency);
            Amount(w, "PrepaidAmount", 0m, invoice.Currency);
            Amount(w, "PayableAmount", totals.PayableAmount, invoice.Currency);
            w.WriteEndElement();

            var lineNo = 1;
            foreach (var lt in totals.Lines)
            {
                w.WriteStartElement("cac", "InvoiceLine", CacNs);
                Cbc(w, "ID", (lineNo++).ToString(Inv));
                w.WriteStartElement("cbc", "InvoicedQuantity", CbcNs);
                w.WriteAttributeString("unitCode", lt.Line.UnitCode);
                w.WriteString(lt.Line.Quantity.ToString("0.######", Inv));
                w.WriteEndElement();
                Amount(w, "LineExtensionAmount", lt.NetAmount, invoice.Currency);

                w.WriteStartElement("cac", "TaxTotal", CacNs);
                Amount(w, "TaxAmount", lt.VatAmount, invoice.Currency);
                Amount(w, "RoundingAmount", lt.AmountWithVat, invoice.Currency);
                w.WriteEndElement();

                w.WriteStartElement("cac", "Item", CacNs);
                Cbc(w, "Name", lt.Line.Name);
                w.WriteStartElement("cac", "ClassifiedTaxCategory", CacNs);
                Cbc(w, "ID", lt.Line.VatCategory.ToString());
                Cbc(w, "Percent", lt.VatRate.ToString("0.00", Inv));
                w.WriteStartElement("cac", "TaxScheme", CacNs);
                Cbc(w, "ID", "VAT");
                w.WriteEndElement();
                w.WriteEndElement(); // ClassifiedTaxCategory
                w.WriteEndElement(); // Item

                w.WriteStartElement("cac", "Price", CacNs);
                Amount(w, "PriceAmount", lt.Line.UnitPrice, invoice.Currency, "0.00####");
                w.WriteEndElement();

                w.WriteEndElement(); // InvoiceLine
            }

            w.WriteEndElement(); // Invoice
        }

        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + sb.ToString();
    }

    /// <summary>KSA-2: positions 1-2 are 01 (standard) or 02 (simplified), then five transaction flags.</summary>
    public static string InvoiceTypeName(Invoice invoice)
    {
        var f = invoice.Flags;
        var chars = new[]
        {
            invoice.Kind == InvoiceKind.Standard ? "01" : "02",
            f.HasFlag(InvoiceFlags.ThirdParty) ? "1" : "0",
            f.HasFlag(InvoiceFlags.Nominal) ? "1" : "0",
            f.HasFlag(InvoiceFlags.Export) ? "1" : "0",
            f.HasFlag(InvoiceFlags.Summary) ? "1" : "0",
            f.HasFlag(InvoiceFlags.SelfBilled) ? "1" : "0",
        };
        return string.Concat(chars);
    }

    private static void WriteAttachmentReference(XmlWriter w, string id, string base64)
    {
        w.WriteStartElement("cac", "AdditionalDocumentReference", CacNs);
        Cbc(w, "ID", id);
        w.WriteStartElement("cac", "Attachment", CacNs);
        w.WriteStartElement("cbc", "EmbeddedDocumentBinaryObject", CbcNs);
        w.WriteAttributeString("mimeCode", "text/plain");
        w.WriteString(base64);
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
    }

    private static void WriteParty(XmlWriter w, Party party, bool isSeller)
    {
        w.WriteStartElement("cac", "Party", CacNs);

        if (!string.IsNullOrWhiteSpace(party.IdentificationNumber))
        {
            w.WriteStartElement("cac", "PartyIdentification", CacNs);
            w.WriteStartElement("cbc", "ID", CbcNs);
            w.WriteAttributeString("schemeID", party.IdentificationScheme ?? (isSeller ? "CRN" : "OTH"));
            w.WriteString(party.IdentificationNumber);
            w.WriteEndElement();
            w.WriteEndElement();
        }

        if (party.Address is { } a)
        {
            w.WriteStartElement("cac", "PostalAddress", CacNs);
            Cbc(w, "StreetName", a.Street);
            Cbc(w, "BuildingNumber", a.BuildingNumber);
            if (!string.IsNullOrWhiteSpace(a.AdditionalNumber))
            {
                Cbc(w, "PlotIdentification", a.AdditionalNumber);
            }
            Cbc(w, "CitySubdivisionName", a.District);
            Cbc(w, "CityName", a.City);
            Cbc(w, "PostalZone", a.PostalCode);
            w.WriteStartElement("cac", "Country", CacNs);
            Cbc(w, "IdentificationCode", a.CountryCode);
            w.WriteEndElement();
            w.WriteEndElement();
        }

        w.WriteStartElement("cac", "PartyTaxScheme", CacNs);
        if (!string.IsNullOrWhiteSpace(party.VatNumber))
        {
            Cbc(w, "CompanyID", party.VatNumber);
        }
        w.WriteStartElement("cac", "TaxScheme", CacNs);
        Cbc(w, "ID", "VAT");
        w.WriteEndElement();
        w.WriteEndElement();

        w.WriteStartElement("cac", "PartyLegalEntity", CacNs);
        Cbc(w, "RegistrationName", party.Name);
        w.WriteEndElement();

        w.WriteEndElement(); // Party
    }

    private static void Cbc(XmlWriter w, string name, string value) => w.WriteElementString("cbc", name, CbcNs, value);

    private static void Amount(XmlWriter w, string name, decimal value, string currency, string format = "0.00")
    {
        w.WriteStartElement("cbc", name, CbcNs);
        w.WriteAttributeString("currencyID", currency);
        w.WriteString(value.ToString(format, Inv));
        w.WriteEndElement();
    }
}
