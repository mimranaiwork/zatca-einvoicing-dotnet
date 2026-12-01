# ZATCA E-Invoicing Toolkit for .NET

A .NET 8 library for **ZATCA (Fatoora) Phase 2** e-invoicing in Saudi Arabia. It turns your ERP or POS data into ZATCA-compliant invoices and talks to ZATCA's APIs for you.

| Feature | Status |
| --- | --- |
| UBL 2.1 XML for standard (B2B) and simplified (B2C) invoices, credit notes and debit notes | ✅ |
| VAT totals by category (S, Z, E, O) with ZATCA rounding | ✅ |
| Local checks for common rejections (VAT number, address, buyer, note references) | ✅ |
| Invoice hash (C14N + SHA-256) and invoice chaining (ICV + PIH) | ✅ |
| Cryptographic stamp: ECDSA secp256k1 signature + XAdES signed properties | ✅ |
| Phase 2 QR code (TLV tags 1–9) | ✅ |
| CSR generation with ZATCA's extensions (template name, SAN) | ✅ |
| API client: compliance CSID, compliance checks, production CSID, renewal, reporting, clearance | ✅ |
| Local signature verifier | ✅ |
| Works on Windows, Linux and macOS (BouncyCastle, no OS curve support needed) | ✅ |

The hashing and signing code verifies the signed sample invoices that ship with ZATCA's official SDK: invoice digest, ECDSA signature, signed-properties digest, certificate digest and QR all match (see [Verification](#verification)).

## Quick start

```csharp
using Zatca.EInvoicing.Models;
using Zatca.EInvoicing.Signing;
using Zatca.EInvoicing.Api;

var invoice = new Invoice
{
    Number = "SIM-0001",
    Kind = InvoiceKind.Simplified,
    IssuedAt = DateTime.Now,
    Counter = 1,                                          // ICV: increases by 1 per invoice, per EGS unit
    PreviousInvoiceHash = Invoice.InitialPreviousInvoiceHash, // PIH: hash of the previous invoice
    Seller = new Party
    {
        Name = "Maximum Speed Tech Supply LTD",
        VatNumber = "399999999900003",
        IdentificationScheme = "CRN",
        IdentificationNumber = "1010010000",
        Address = new Address
        {
            Street = "Prince Sultan", BuildingNumber = "2322", District = "Al-Murabba",
            City = "Riyadh", PostalCode = "23333",
        },
    },
    Lines =
    [
        new InvoiceLine { Name = "Laptop stand", Quantity = 2, UnitPrice = 120m },
        new InvoiceLine { Name = "USB-C cable", Quantity = 5, UnitPrice = 25.50m },
    ],
};

var signer = InvoiceSigner.FromPem(certificatePem, privateKeyPem);
SignedInvoice signed = signer.Sign(invoice);

// signed.Xml          -> the stamped UBL XML
// signed.Qr           -> base64 QR payload to print on the receipt
// signed.InvoiceHash  -> store it; it is the next invoice's PreviousInvoiceHash

var client = new ZatcaClient(ZatcaEnvironment.Simulation);
var result = await client.ReportAsync(productionCredentials, signed);   // simplified (B2C)
// var result = await client.ClearAsync(productionCredentials, signed); // standard (B2B)
```

## Onboarding an EGS unit

Every device or system that issues invoices (an "EGS unit") needs its own cryptographic stamp identifier (CSID):

```csharp
var csr = CsrGenerator.Generate(new CsrOptions
{
    CommonName = "POS-01",
    SolutionName = "MyPOS", Model = "v1", SerialNumber = Guid.NewGuid().ToString(),
    VatNumber = "399999999900003",
    OrganizationUnit = "Riyadh Branch",
    OrganizationName = "Maximum Speed Tech Supply LTD",
    Location = "Riyadh", Industry = "Retail",
    Environment = ZatcaEnvironment.Simulation,
});
// Store csr.PrivateKeyPem securely. It never leaves your system.

var client = new ZatcaClient(ZatcaEnvironment.Simulation);
var compliance = await client.RequestComplianceCsidAsync(csr.CsrBase64, otp);  // OTP from the Fatoora portal
// Sign and submit sample documents with compliance.ToCredentials() via CheckComplianceAsync(...)
var production = await client.RequestProductionCsidAsync(compliance.ToCredentials(), compliance.RequestId);
```

## Demo

```bash
# Offline: signs six sample documents with a self-signed test certificate, writes XML + QR PNGs to ./output
dotnet run --project samples/Zatca.Demo

# Live: onboards on ZATCA's developer-portal sandbox (OTP 123345) and runs the compliance checks
dotnet run --project samples/Zatca.Demo -- sandbox

# Live: same against the simulation environment, with an OTP from the Fatoora simulation portal
dotnet run --project samples/Zatca.Demo -- simulation 123456
```

## Environments

| Environment | Base URL | OTP |
| --- | --- | --- |
| `Sandbox` | `https://gw-fatoora.zatca.gov.sa/e-invoicing/developer-portal/` | always `123345` |
| `Simulation` | `https://gw-fatoora.zatca.gov.sa/e-invoicing/simulation/` | from the Fatoora simulation portal |
| `Production` | `https://gw-fatoora.zatca.gov.sa/e-invoicing/core/` | from the Fatoora portal |

## Verification

```bash
dotnet test
```

To also check against ZATCA's own signed samples, download the official SDK from the ZATCA developer portal and point the tests at its `Data` folder:

```bash
ZATCA_SDK_DATA=/path/to/zatca-einvoicing-sdk/Data dotnet test
```

Five of the six signed samples (simplified invoice, both credit notes, both debit notes) verify end to end. The standard invoice sample in some SDK releases carries a digest that does not match its own content, so the test skips it.

## Project layout

```
src/Zatca.EInvoicing/
  Models/       Invoice model, totals, local validation
  Xml/          UBL 2.1 writer
  Signing/      hashing, ECDSA/XAdES stamp, certificates and keys, verifier
  Qr/           TLV QR encoder/decoder
  Onboarding/   CSR generator
  Api/          ZATCA API client
samples/Zatca.Demo/   console demo
tests/                xUnit tests
```

## Not yet covered

- Document-level and line-level allowances and charges (discounts)
- Foreign currency invoices (SAR only for now)
- Prepayment and summary invoices
- XSD and Schematron validation inside the library (ZATCA's compliance API and SDK cover this today)
