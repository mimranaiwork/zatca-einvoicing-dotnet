# ZATCA E-Invoicing Toolkit for .NET

**Add ZATCA (Fatoora) Phase 2 e-invoicing to your ERP or POS in days, not months.**

A .NET 8 library that builds ZATCA-compliant invoices, stamps them cryptographically, generates the QR code, and talks to ZATCA's onboarding, reporting and clearance APIs. It runs on Windows, Linux and macOS, with no native dependencies.

![Live run against ZATCA's sandbox](docs/sandbox-demo.svg)

*A real run against ZATCA's developer-portal sandbox: the toolkit registers a device, all six document types pass ZATCA's validation, and a production certificate is issued.*

---

## Who this is for

- **ERP and accounting software vendors** selling to Saudi businesses that are being called into Phase 2 integration waves.
- **POS and retail system vendors** that need to stamp and report simplified (B2C) invoices within 24 hours.
- **In-house .NET teams** that would rather own the integration than rent a middleware platform per invoice.

## Verified against ZATCA

| Check | Result |
| --- | --- |
| Device onboarding (CSR → compliance CSID → production CSID) on ZATCA's sandbox | ✅ Issued |
| Standard invoice, credit note, debit note (B2B, clearance) | ✅ `CLEARED`, PASS, no warnings |
| Simplified invoice, credit note, debit note (B2C, reporting) | ✅ `REPORTED`, PASS, no warnings |
| ZATCA SDK signed samples: invoice hash, ECDSA signature, signed properties, certificate digest, QR | ✅ 5 of 6 match ([why not 6](#verification)) |
| CI build and tests on Windows, Linux and macOS | ✅ |

## Features

**Invoices**
- UBL 2.1 XML for standard (B2B) and simplified (B2C) tax invoices, credit notes and debit notes
- VAT breakdown by category (S, Z, E, O) with exemption reasons and ZATCA rounding
- Invoice counter (ICV) and previous-invoice-hash (PIH) chaining
- Local checks that catch common rejections before submission (VAT number format, address rules, buyer requirements, note references)

**Cryptographic stamp**
- Invoice hash using ZATCA's canonicalization rules
- ECDSA secp256k1 signature with XAdES signed properties, matching the layout ZATCA's validator expects
- Phase 2 QR code (TLV tags 1 to 9), ready to print on receipts
- A local verifier to check a stamped invoice before it leaves your system

**ZATCA APIs**
- CSR generation with ZATCA's certificate template and subject-alternative-name fields
- Compliance CSID, compliance checks, production CSID and CSID renewal
- Reporting (simplified) and clearance (standard), with typed validation results
- Sandbox, simulation and production environments

## How it works

```mermaid
flowchart LR
    A[Your ERP / POS data] --> B[Invoice model]
    B --> C[UBL 2.1 XML]
    C --> D[Hash + ECDSA/XAdES stamp + QR]
    D --> E{Invoice type}
    E -- Standard B2B --> F[Clearance API]
    E -- Simplified B2C --> G[Reporting API<br/>within 24h]
    F --> H[Cleared XML to buyer]
    G --> I[Printed receipt with QR]
```

## Quick start

```csharp
using Zatca.EInvoicing.Api;
using Zatca.EInvoicing.Models;
using Zatca.EInvoicing.Signing;

var invoice = new Invoice
{
    Number = "SIM-0001",
    Kind = InvoiceKind.Simplified,
    IssuedAt = DateTime.Now,
    Counter = 1,                                              // ICV: +1 per invoice, per device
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

// signed.Xml          the stamped UBL XML
// signed.Qr           base64 QR payload for the receipt
// signed.InvoiceHash  store it: it becomes the next invoice's PreviousInvoiceHash

var client = new ZatcaClient(ZatcaEnvironment.Simulation);
var result = await client.ReportAsync(productionCredentials, signed);   // simplified (B2C)
// var result = await client.ClearAsync(productionCredentials, signed); // standard (B2B)

if (!result.Accepted)
    foreach (var e in result.ValidationResults!.ErrorMessages) Console.WriteLine(e);
```

## Onboarding a device (EGS unit)

Each device or system that issues invoices needs its own cryptographic stamp identifier (CSID):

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
var compliance = await client.RequestComplianceCsidAsync(csr.CsrBase64, otp); // OTP from the Fatoora portal
// Sign sample documents with compliance.ToCredentials() and submit them with CheckComplianceAsync(...)
var production = await client.RequestProductionCsidAsync(compliance.ToCredentials(), compliance.RequestId);
```

## Try the demo

```bash
# Offline: signs six sample documents with a self-signed test certificate, writes XML and QR PNGs to ./output
dotnet run --project samples/Zatca.Demo

# Live: onboards on ZATCA's developer-portal sandbox (OTP 123345) and runs all compliance checks
dotnet run --project samples/Zatca.Demo -- sandbox

# Live: the same against the simulation environment, with an OTP from the Fatoora simulation portal
dotnet run --project samples/Zatca.Demo -- simulation 123456
```

In Visual Studio: right-click **Zatca.Demo**, open **Properties → Debug → Open debug launch profiles UI**, set **Command line arguments** to `sandbox`, and press F5.

## Integration notes for vendors

- **One counter and hash chain per device.** Persist the ICV and the last invoice hash per EGS unit, and update them in the same transaction that saves the invoice.
- **Simplified invoices:** give the receipt to the customer immediately, then report within 24 hours. A background queue with retries works well.
- **Standard invoices:** clear them before sending them to the buyer, and send the buyer the `ClearedInvoiceXml` that ZATCA returns.
- **Keep private keys out of the database** where you can. A key vault or HSM is better for production.
- **Warnings (HTTP 202) are accepted.** Log them and fix them, but don't block the sale.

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

Five of the six signed samples (simplified invoice, both credit notes, both debit notes) verify end to end. In some SDK releases, the stored hash in the standard invoice sample doesn't match the sample's own content, so the test skips that file.

## Project layout

```
src/Zatca.EInvoicing/
  Models/       invoice model, totals, local validation
  Xml/          UBL 2.1 writer
  Signing/      hashing, ECDSA/XAdES stamp, certificates and keys, verifier
  Qr/           TLV QR encoder and decoder
  Onboarding/   CSR generator
  Api/          ZATCA API client
samples/Zatca.Demo/   console demo (offline, sandbox, simulation)
tests/                xUnit tests
```

## Roadmap

- [x] Invoices, credit and debit notes (standard and simplified)
- [x] Cryptographic stamp, QR, onboarding, reporting and clearance
- [x] Live sandbox run with all six document types passing
- [ ] Line and document-level discounts and charges
- [ ] Foreign currency invoices
- [ ] Prepayment and summary invoices
- [ ] Hosted REST API for non-.NET systems (POS, PHP, Node, Python)
- [ ] NuGet package

## Licensing and support

This toolkit is available for **commercial licensing**, with integration support for ERP and POS vendors in Saudi Arabia. Options include a source license, a per-installation license, or a done-for-you integration into your product.

For licensing, a demo, or integration help, contact [Muhammad Imran](https://github.com/mimranaiwork) on GitHub.

Copyright © 2026 Muhammad Imran. All rights reserved.
