using System.Text;

namespace Zatca.EInvoicing.Qr;

/// <summary>Values carried in the ZATCA QR code (KSA-14).</summary>
public sealed record QrData
{
    /// <summary>Tag 1: seller name.</summary>
    public required string SellerName { get; init; }

    /// <summary>Tag 2: seller VAT number.</summary>
    public required string VatNumber { get; init; }

    /// <summary>Tag 3: invoice timestamp, e.g. 2026-12-01T10:15:00.</summary>
    public required string Timestamp { get; init; }

    /// <summary>Tag 4: invoice total including VAT.</summary>
    public required string TotalWithVat { get; init; }

    /// <summary>Tag 5: VAT total.</summary>
    public required string VatTotal { get; init; }

    /// <summary>Tag 6: base64 invoice hash (Phase 2).</summary>
    public string? InvoiceHash { get; init; }

    /// <summary>Tag 7: base64 ECDSA signature (Phase 2).</summary>
    public string? Signature { get; init; }

    /// <summary>Tag 8: DER encoded public key (SubjectPublicKeyInfo) (Phase 2).</summary>
    public byte[]? PublicKey { get; init; }

    /// <summary>Tag 9: signature of the cryptographic stamp certificate. Simplified invoices only (Phase 2).</summary>
    public byte[]? CertificateSignature { get; init; }
}

/// <summary>Encodes and decodes the ZATCA QR payload: a base64 string of tag-length-value records.</summary>
public static class ZatcaQr
{
    public static string Encode(QrData data)
    {
        using var ms = new MemoryStream();
        Write(ms, 1, Encoding.UTF8.GetBytes(data.SellerName));
        Write(ms, 2, Encoding.UTF8.GetBytes(data.VatNumber));
        Write(ms, 3, Encoding.UTF8.GetBytes(data.Timestamp));
        Write(ms, 4, Encoding.UTF8.GetBytes(data.TotalWithVat));
        Write(ms, 5, Encoding.UTF8.GetBytes(data.VatTotal));
        if (data.InvoiceHash is not null) Write(ms, 6, Encoding.UTF8.GetBytes(data.InvoiceHash));
        if (data.Signature is not null) Write(ms, 7, Encoding.UTF8.GetBytes(data.Signature));
        if (data.PublicKey is not null) Write(ms, 8, data.PublicKey);
        if (data.CertificateSignature is not null) Write(ms, 9, data.CertificateSignature);
        return Convert.ToBase64String(ms.ToArray());
    }

    /// <summary>Decodes a base64 TLV payload into its raw tag values.</summary>
    public static IReadOnlyDictionary<int, byte[]> DecodeRaw(string base64)
    {
        var bytes = Convert.FromBase64String(base64);
        var result = new Dictionary<int, byte[]>();
        var i = 0;
        while (i < bytes.Length)
        {
            if (i + 2 > bytes.Length) throw new FormatException("Truncated TLV record.");
            int tag = bytes[i];
            int len = bytes[i + 1];
            i += 2;
            if (i + len > bytes.Length) throw new FormatException($"Tag {tag} length {len} runs past the end of the data.");
            result[tag] = bytes[i..(i + len)];
            i += len;
        }
        return result;
    }

    public static QrData Decode(string base64)
    {
        var raw = DecodeRaw(base64);
        string? Text(int t) => raw.TryGetValue(t, out var v) ? Encoding.UTF8.GetString(v) : null;
        return new QrData
        {
            SellerName = Text(1) ?? "",
            VatNumber = Text(2) ?? "",
            Timestamp = Text(3) ?? "",
            TotalWithVat = Text(4) ?? "",
            VatTotal = Text(5) ?? "",
            InvoiceHash = Text(6),
            Signature = Text(7),
            PublicKey = raw.GetValueOrDefault(8),
            CertificateSignature = raw.GetValueOrDefault(9),
        };
    }

    private static void Write(Stream s, byte tag, byte[] value)
    {
        if (value.Length > 255)
        {
            throw new ArgumentException($"QR tag {tag} is {value.Length} bytes; ZATCA TLV values are limited to 255 bytes.");
        }
        s.WriteByte(tag);
        s.WriteByte((byte)value.Length);
        s.Write(value);
    }
}
