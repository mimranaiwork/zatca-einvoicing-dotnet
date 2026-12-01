using Zatca.EInvoicing.Models;

namespace Zatca.EInvoicing.Tests;

internal static class SampleInvoices
{
    public static Party Seller => new()
    {
        Name = "Maximum Speed Tech Supply LTD",
        VatNumber = "399999999900003",
        IdentificationScheme = "CRN",
        IdentificationNumber = "1010010000",
        Address = new Address
        {
            Street = "Prince Sultan",
            BuildingNumber = "2322",
            District = "Al-Murabba",
            City = "Riyadh",
            PostalCode = "23333",
        },
    };

    public static Party Buyer => new()
    {
        Name = "Fatoora Samples LTD",
        VatNumber = "399999999800003",
        Address = new Address
        {
            Street = "Salah Al-Din",
            BuildingNumber = "1111",
            District = "Al-Murooj",
            City = "Riyadh",
            PostalCode = "12222",
        },
    };

    public static Invoice Simplified(long counter = 1) => new()
    {
        Number = "SME00010",
        Uuid = Guid.Parse("8e6000cf-1a98-4174-b3e7-b5d5954bc10d"),
        Kind = InvoiceKind.Simplified,
        IssuedAt = new DateTime(2026, 12, 1, 9, 30, 0),
        Counter = counter,
        Seller = Seller,
        Lines =
        [
            new InvoiceLine { Name = "Book", Quantity = 33, UnitPrice = 3m },
            new InvoiceLine { Name = "Pen", Quantity = 3, UnitPrice = 34m },
        ],
    };

    public static Invoice Standard() => Simplified() with
    {
        Number = "STD00001",
        Uuid = Guid.Parse("3cf5ee18-ee25-44ea-a444-2c37ba7f28be"),
        Kind = InvoiceKind.Standard,
        Buyer = Buyer,
        PaymentMeansCode = "42",
    };
}
