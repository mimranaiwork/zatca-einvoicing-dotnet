using System.Text.RegularExpressions;

namespace Zatca.EInvoicing.Models;

/// <summary>Thrown when an invoice breaks a ZATCA business rule that can be checked before submission.</summary>
public sealed class InvoiceValidationException(IReadOnlyList<string> errors)
    : Exception("Invoice is not valid for ZATCA: " + string.Join("; ", errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

/// <summary>
/// Local pre-checks for the most common ZATCA rejections. This is not a replacement for the
/// ZATCA validator (compliance API or SDK); it catches mistakes early, before signing.
/// </summary>
public static partial class InvoiceValidator
{
    public static IReadOnlyList<string> Validate(Invoice invoice)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(invoice.Number)) errors.Add("Invoice number is required.");
        if (invoice.Counter < 1) errors.Add("Invoice counter (ICV) must be 1 or more.");
        if (invoice.Currency != "SAR") errors.Add("Only SAR invoices are supported in this version.");
        if (invoice.Lines.Count == 0) errors.Add("At least one invoice line is required.");

        ValidateParty(invoice.Seller, "Seller", requireVat: true, requireAddress: true, errors);

        if (invoice.Kind == InvoiceKind.Standard)
        {
            if (invoice.Buyer is null)
            {
                errors.Add("Standard invoices need a buyer.");
            }
            else
            {
                ValidateParty(invoice.Buyer, "Buyer", requireVat: false, requireAddress: true, errors);
                if (string.IsNullOrWhiteSpace(invoice.Buyer.VatNumber) && string.IsNullOrWhiteSpace(invoice.Buyer.IdentificationNumber))
                {
                    errors.Add("Buyer needs a VAT number or another identifier (BR-KSA-14).");
                }
            }
        }
        else if (invoice.Buyer is not null)
        {
            ValidateParty(invoice.Buyer, "Buyer", requireVat: false, requireAddress: false, errors);
        }

        if (invoice.Type != DocumentType.Invoice)
        {
            if (string.IsNullOrWhiteSpace(invoice.BillingReference)) errors.Add("Credit and debit notes need the original invoice number (BR-KSA-56).");
            if (string.IsNullOrWhiteSpace(invoice.NoteReason)) errors.Add("Credit and debit notes need a reason (BR-KSA-17).");
        }

        for (var i = 0; i < invoice.Lines.Count; i++)
        {
            var l = invoice.Lines[i];
            var at = $"Line {i + 1}";
            if (string.IsNullOrWhiteSpace(l.Name)) errors.Add($"{at}: name is required.");
            if (l.Quantity <= 0) errors.Add($"{at}: quantity must be positive.");
            if (l.UnitPrice < 0) errors.Add($"{at}: unit price cannot be negative.");
            if (l.VatCategory == VatCategory.S && l.VatRate <= 0) errors.Add($"{at}: standard rated lines need a VAT rate above zero.");
            if (l.VatCategory != VatCategory.S && (string.IsNullOrWhiteSpace(l.ExemptionReasonCode) || string.IsNullOrWhiteSpace(l.ExemptionReason)))
            {
                errors.Add($"{at}: categories Z, E and O need an exemption reason code and text (BR-KSA-69).");
            }
        }

        return errors;
    }

    public static void EnsureValid(Invoice invoice)
    {
        var errors = Validate(invoice);
        if (errors.Count > 0) throw new InvoiceValidationException(errors);
    }

    private static void ValidateParty(Party p, string role, bool requireVat, bool requireAddress, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(p.Name)) errors.Add($"{role}: name is required.");

        if (requireVat && string.IsNullOrWhiteSpace(p.VatNumber)) errors.Add($"{role}: VAT number is required.");
        if (!string.IsNullOrWhiteSpace(p.VatNumber) && !VatRegex().IsMatch(p.VatNumber))
        {
            errors.Add($"{role}: VAT number must be 15 digits starting and ending with 3 (BR-KSA-39/40).");
        }

        if (requireAddress && p.Address is null)
        {
            errors.Add($"{role}: address is required.");
        }

        if (p.Address is { CountryCode: "SA" } a)
        {
            if (!FourDigits().IsMatch(a.BuildingNumber)) errors.Add($"{role}: building number must be 4 digits (BR-KSA-37).");
            if (!FiveDigits().IsMatch(a.PostalCode)) errors.Add($"{role}: postal code must be 5 digits (BR-KSA-66).");
        }
    }

    [GeneratedRegex("^3[0-9]{13}3$")]
    private static partial Regex VatRegex();

    [GeneratedRegex("^[0-9]{4}$")]
    private static partial Regex FourDigits();

    [GeneratedRegex("^[0-9]{5}$")]
    private static partial Regex FiveDigits();
}
