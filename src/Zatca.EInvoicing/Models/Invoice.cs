namespace Zatca.EInvoicing.Models;

/// <summary>Whether the document is a B2B/B2G tax invoice (cleared) or a B2C simplified invoice (reported).</summary>
public enum InvoiceKind
{
    /// <summary>Standard tax invoice (B2B/B2G). Must be cleared by ZATCA before it is shared with the buyer.</summary>
    Standard,

    /// <summary>Simplified tax invoice (B2C). Shared immediately and reported to ZATCA within 24 hours.</summary>
    Simplified,
}

/// <summary>UBL InvoiceTypeCode values used by ZATCA.</summary>
public enum DocumentType
{
    Invoice = 388,
    DebitNote = 383,
    CreditNote = 381,
}

/// <summary>UNCL5305 VAT category codes accepted by ZATCA.</summary>
public enum VatCategory
{
    /// <summary>Standard rate (15%).</summary>
    S,

    /// <summary>Zero rated.</summary>
    Z,

    /// <summary>Exempt from VAT.</summary>
    E,

    /// <summary>Not subject to VAT (out of scope).</summary>
    O,
}

/// <summary>A postal address in the ZATCA (Saudi national address) layout.</summary>
public sealed record Address
{
    public required string Street { get; init; }

    /// <summary>Four digit building number (BR-KSA-37).</summary>
    public required string BuildingNumber { get; init; }

    public string? AdditionalNumber { get; init; }

    /// <summary>District (CitySubdivisionName).</summary>
    public required string District { get; init; }

    public required string City { get; init; }

    /// <summary>Five digit postal code (BR-KSA-66).</summary>
    public required string PostalCode { get; init; }

    /// <summary>ISO 3166-1 alpha-2 country code.</summary>
    public string CountryCode { get; init; } = "SA";
}

/// <summary>Seller or buyer.</summary>
public sealed record Party
{
    /// <summary>Legal registration name.</summary>
    public required string Name { get; init; }

    /// <summary>15 digit VAT registration number (starts and ends with 3 for Saudi taxpayers).</summary>
    public string? VatNumber { get; init; }

    /// <summary>Other identifier scheme, e.g. CRN (commercial registration), MOM, MLS, 700, SAG, NAT, GCC, IQA, PAS, OTH.</summary>
    public string? IdentificationScheme { get; init; }

    public string? IdentificationNumber { get; init; }

    public Address? Address { get; init; }
}

/// <summary>A single invoice line.</summary>
public sealed record InvoiceLine
{
    public required string Name { get; init; }

    public required decimal Quantity { get; init; }

    /// <summary>Net unit price, excluding VAT.</summary>
    public required decimal UnitPrice { get; init; }

    /// <summary>UN/ECE rec 20 unit code. PCE (piece) by default.</summary>
    public string UnitCode { get; init; } = "PCE";

    public VatCategory VatCategory { get; init; } = VatCategory.S;

    /// <summary>VAT rate in percent. Ignored (forced to 0) for Z, E and O categories.</summary>
    public decimal VatRate { get; init; } = 15m;

    /// <summary>Exemption reason code (e.g. VATEX-SA-29) required for Z, E and O categories.</summary>
    public string? ExemptionReasonCode { get; init; }

    public string? ExemptionReason { get; init; }
}

/// <summary>
/// A ZATCA e-invoice (invoice, credit note or debit note) before it is serialized and stamped.
/// </summary>
public sealed record Invoice
{
    /// <summary>Your own invoice number (cbc:ID).</summary>
    public required string Number { get; init; }

    /// <summary>Unique identifier of the document (cbc:UUID).</summary>
    public Guid Uuid { get; init; } = Guid.NewGuid();

    public InvoiceKind Kind { get; init; } = InvoiceKind.Simplified;

    public DocumentType Type { get; init; } = DocumentType.Invoice;

    /// <summary>Issue date and time, in Saudi local time as printed on the invoice.</summary>
    public required DateTime IssuedAt { get; init; }

    /// <summary>Supply date. Required for standard invoices (KSA-5); defaults to the issue date.</summary>
    public DateOnly? SupplyDate { get; init; }

    /// <summary>Invoice counter value (ICV, KSA-16). Strictly increasing per EGS unit, never reset.</summary>
    public required long Counter { get; init; }

    /// <summary>Base64 hash of the previous invoice issued by this EGS unit (PIH, KSA-13). Use <see cref="InitialPreviousInvoiceHash"/> for the first one.</summary>
    public string PreviousInvoiceHash { get; init; } = InitialPreviousInvoiceHash;

    public required Party Seller { get; init; }

    /// <summary>Buyer. Required for standard invoices, optional for simplified ones.</summary>
    public Party? Buyer { get; init; }

    public required IReadOnlyList<InvoiceLine> Lines { get; init; }

    public string Currency { get; init; } = "SAR";

    /// <summary>UNTDID 4461 payment means code: 10 cash, 30 credit, 42 bank account, 48 bank card, 1 not defined.</summary>
    public string PaymentMeansCode { get; init; } = "10";

    /// <summary>Number of the original invoice. Required for credit and debit notes (BR-KSA-56).</summary>
    public string? BillingReference { get; init; }

    /// <summary>Reason for issuing a credit or debit note (BR-KSA-17).</summary>
    public string? NoteReason { get; init; }

    /// <summary>Free text note.</summary>
    public string? Note { get; init; }

    /// <summary>Third-party, nominal, export, summary or self-billed flags (KSA-2 positions 3-7).</summary>
    public InvoiceFlags Flags { get; init; } = InvoiceFlags.None;

    /// <summary>
    /// The PIH value ZATCA expects for the very first invoice of an EGS unit:
    /// base64 of the hex SHA-256 of the string "0".
    /// </summary>
    public const string InitialPreviousInvoiceHash =
        "NWZlY2ViNjZmZmM4NmYzOGQ5NTI3ODZjNmQ2OTZjNzljMmRiYzIzOWRkNGU5MWI0NjcyOWQ3M2EyN2ZiNTdlOQ==";
}

/// <summary>Transaction flags encoded in positions 3-7 of the InvoiceTypeCode name attribute.</summary>
[Flags]
public enum InvoiceFlags
{
    None = 0,
    ThirdParty = 1,
    Nominal = 2,
    Export = 4,
    Summary = 8,
    SelfBilled = 16,
}
