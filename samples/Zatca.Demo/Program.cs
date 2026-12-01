using QRCoder;
using Zatca.EInvoicing.Api;
using Zatca.EInvoicing.Models;
using Zatca.EInvoicing.Onboarding;
using Zatca.EInvoicing.Signing;

// Usage:
//   dotnet run --project samples/Zatca.Demo                 -> offline demo with a self-signed test certificate
//   dotnet run --project samples/Zatca.Demo -- sandbox      -> onboard on the ZATCA developer portal sandbox and run compliance checks
//   dotnet run --project samples/Zatca.Demo -- simulation <OTP>  -> same against the simulation environment

var mode = args.FirstOrDefault() ?? "offline";
var outDir = Path.Combine(Directory.GetCurrentDirectory(), "output");
Directory.CreateDirectory(outDir);

var seller = new Party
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

var buyer = new Party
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

var lines = new List<InvoiceLine>
{
    new() { Name = "Laptop stand", Quantity = 2, UnitPrice = 120m },
    new() { Name = "USB-C cable", Quantity = 5, UnitPrice = 25.50m },
};

// Saudi local time (UTC+3) is what goes on the invoice.
var now = DateTime.UtcNow.AddHours(3);
now = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second);

// The six documents ZATCA's compliance step expects for an EGS unit allowed to issue both types.
Invoice Doc(string number, InvoiceKind kind, DocumentType type, long counter) => new()
{
    Number = number,
    Kind = kind,
    Type = type,
    IssuedAt = now,
    Counter = counter,
    Seller = seller,
    Buyer = kind == InvoiceKind.Standard ? buyer : null,
    Lines = lines,
    PaymentMeansCode = "10",
    BillingReference = type == DocumentType.Invoice ? null : "INV-0001",
    NoteReason = type == DocumentType.Invoice ? null : "Price adjustment",
};

var documents = new[]
{
    Doc("STD-0001", InvoiceKind.Standard, DocumentType.Invoice, 1),
    Doc("STD-CN-0001", InvoiceKind.Standard, DocumentType.CreditNote, 2),
    Doc("STD-DN-0001", InvoiceKind.Standard, DocumentType.DebitNote, 3),
    Doc("SIM-0001", InvoiceKind.Simplified, DocumentType.Invoice, 4),
    Doc("SIM-CN-0001", InvoiceKind.Simplified, DocumentType.CreditNote, 5),
    Doc("SIM-DN-0001", InvoiceKind.Simplified, DocumentType.DebitNote, 6),
};

try
{
    switch (mode)
    {
        case "offline":
            RunOffline();
            break;
        case "sandbox":
            await RunOnlineAsync(ZatcaEnvironment.Sandbox, "123345");
            break;
        case "simulation":
            await RunOnlineAsync(ZatcaEnvironment.Simulation, args.ElementAtOrDefault(1)
                ?? throw new ArgumentException("Pass the OTP from the Fatoora simulation portal: simulation <OTP>"));
            break;
        default:
            Console.Error.WriteLine($"Unknown mode '{mode}'. Use offline, sandbox or simulation <OTP>.");
            return 1;
    }
}
catch (ZatcaApiException ex)
{
    Console.Error.WriteLine($"\nZATCA returned HTTP {(int)ex.StatusCode} {ex.StatusCode}.");
    Console.Error.WriteLine("Response body:");
    Console.Error.WriteLine(string.IsNullOrWhiteSpace(ex.Body) ? "(empty)" : ex.Body);
    Console.Error.WriteLine($"\nRequest files (CSR, signed XML) are in {outDir}");
    return 2;
}

return 0;

void RunOffline()
{
    Console.WriteLine("Offline demo: signing with a self-signed secp256k1 test certificate.\n");
    var (cert, key) = TestCertificate.Create();
    var signer = new InvoiceSigner(cert, key);

    var pih = Invoice.InitialPreviousInvoiceHash;
    foreach (var doc in documents)
    {
        var signed = signer.Sign(doc with { PreviousInvoiceHash = pih });
        pih = signed.InvoiceHash; // chain: each invoice carries the previous one's hash
        Save(doc, signed);
        var check = SignatureVerifier.Verify(signed.Xml);
        Console.WriteLine($"{doc.Number,-12} hash {signed.InvoiceHash}  local check: {(check.IsValid ? "OK" : string.Join("; ", check.Errors))}");
    }

    Console.WriteLine($"\nXML and QR images written to {outDir}");
}

async Task RunOnlineAsync(ZatcaEnvironment env, string otp)
{
    Console.WriteLine($"Onboarding an EGS unit on the ZATCA {env} environment.\n");
    var client = new ZatcaClient(env);

    // 1. CSR + compliance CSID
    var csr = CsrGenerator.Generate(new CsrOptions
    {
        CommonName = $"TST-886431145-{seller.VatNumber}",
        SolutionName = "ZatcaToolkit",
        Model = "Demo",
        SerialNumber = Guid.NewGuid().ToString(),
        VatNumber = seller.VatNumber!,
        OrganizationUnit = "Riyadh Branch",
        OrganizationName = seller.Name,
        Location = "Riyadh",
        Industry = "Retail",
        Environment = env,
    });
    File.WriteAllText(Path.Combine(outDir, "egs-private-key.pem"), csr.PrivateKeyPem);
    File.WriteAllText(Path.Combine(outDir, "egs.csr"), csr.CsrPem);

    var csid = await client.RequestComplianceCsidAsync(csr.CsrBase64, otp);
    Console.WriteLine($"Compliance CSID: request {csid.RequestId}, {csid.DispositionMessage}");
    var compliance = csid.ToCredentials();
    var signer = new InvoiceSigner(compliance.Certificate, csr.PrivateKey);

    // 2. Compliance checks for each document type
    var pih = Invoice.InitialPreviousInvoiceHash;
    foreach (var doc in documents)
    {
        var signed = signer.Sign(doc with { PreviousInvoiceHash = pih });
        pih = signed.InvoiceHash;
        Save(doc, signed);
        var res = await client.CheckComplianceAsync(compliance, signed);
        var v = res.ValidationResults;
        Console.WriteLine($"{doc.Number,-12} {(int)res.StatusCode} {res.ReportingStatus ?? res.ClearanceStatus} {v?.Status}");
        foreach (var m in v?.WarningMessages ?? []) Console.WriteLine($"    warning {m}");
        foreach (var m in v?.ErrorMessages ?? []) Console.WriteLine($"    error   {m}");
    }

    // 3. Production CSID
    var production = await client.RequestProductionCsidAsync(compliance, csid.RequestId);
    Console.WriteLine($"\nProduction CSID: request {production.RequestId}, {production.DispositionMessage}");
    File.WriteAllText(Path.Combine(outDir, "production-csid.json"),
        System.Text.Json.JsonSerializer.Serialize(production, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine($"Private key, CSR and CSID saved in {outDir}. Keep them secret.");
}

void Save(Invoice doc, SignedInvoice signed)
{
    File.WriteAllText(Path.Combine(outDir, $"{doc.Number}.xml"), signed.Xml);
    using var qr = new QRCodeGenerator().CreateQrCode(signed.Qr, QRCodeGenerator.ECCLevel.M);
    File.WriteAllBytes(Path.Combine(outDir, $"{doc.Number}-qr.png"), new PngByteQRCode(qr).GetGraphic(6));
}
