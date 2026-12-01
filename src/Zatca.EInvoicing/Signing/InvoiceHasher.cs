using System.Security.Cryptography;
using System.Security.Cryptography.Xml;
using System.Xml;
using Zatca.EInvoicing.Xml;

namespace Zatca.EInvoicing.Signing;

/// <summary>
/// Computes the invoice hash (KSA-13 / ds:DigestValue of the invoice reference) the way ZATCA does:
/// remove ext:UBLExtensions, cac:Signature and the QR AdditionalDocumentReference,
/// keep all other whitespace as it is, canonicalize (C14N), then SHA-256.
/// </summary>
public static class InvoiceHasher
{
    /// <summary>Canonical bytes of the invoice with the signature-related elements removed.</summary>
    public static byte[] CanonicalBytes(string xml)
    {
        var doc = Load(xml);
        var ns = Namespaces(doc);
        var root = doc.DocumentElement!;

        RemoveAll(root.SelectNodes("ext:UBLExtensions", ns));
        RemoveAll(root.SelectNodes("cac:Signature", ns));
        RemoveAll(root.SelectNodes("cac:AdditionalDocumentReference[cbc:ID='QR']", ns));

        var transform = new XmlDsigC14NTransform(includeComments: false);
        transform.LoadInput(doc);
        using var output = (Stream)transform.GetOutput(typeof(Stream));
        using var ms = new MemoryStream();
        output.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>Raw SHA-256 of the canonical invoice.</summary>
    public static byte[] HashBytes(string xml) => SHA256.HashData(CanonicalBytes(xml));

    /// <summary>Base64 SHA-256 of the canonical invoice. This is the value sent as <c>invoiceHash</c> and used as the next invoice's PIH.</summary>
    public static string Hash(string xml) => Convert.ToBase64String(HashBytes(xml));

    internal static XmlDocument Load(string xml)
    {
        var doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        });
        doc.Load(reader);
        return doc;
    }

    internal static XmlNamespaceManager Namespaces(XmlDocument doc)
    {
        var ns = new XmlNamespaceManager(doc.NameTable);
        ns.AddNamespace("inv", UblInvoiceWriter.InvoiceNs);
        ns.AddNamespace("cac", UblInvoiceWriter.CacNs);
        ns.AddNamespace("cbc", UblInvoiceWriter.CbcNs);
        ns.AddNamespace("ext", UblInvoiceWriter.ExtNs);
        ns.AddNamespace("ds", "http://www.w3.org/2000/09/xmldsig#");
        ns.AddNamespace("xades", "http://uri.etsi.org/01903/v1.3.2#");
        return ns;
    }

    private static void RemoveAll(XmlNodeList? nodes)
    {
        if (nodes is null) return;
        foreach (var n in nodes.Cast<XmlNode>().ToList())
        {
            n.ParentNode!.RemoveChild(n);
        }
    }
}
