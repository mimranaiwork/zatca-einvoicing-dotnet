using Org.BouncyCastle.Asn1.Sec;
using Org.BouncyCastle.Asn1.X9;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.Security;

namespace Zatca.EInvoicing.Signing;

/// <summary>Helpers for the secp256k1 keys ZATCA requires.</summary>
public static class EcKeys
{
    /// <summary>Generates a new secp256k1 key pair.</summary>
    public static AsymmetricCipherKeyPair Generate()
    {
        var curve = ECNamedCurveTable.GetByName("secp256k1");
        var domain = new ECDomainParameters(curve.Curve, curve.G, curve.N, curve.H, curve.GetSeed());
        var gen = new ECKeyPairGenerator();
        gen.Init(new ECKeyGenerationParameters(new ECNamedDomainParameters(SecObjectIdentifiers.SecP256k1, domain), new SecureRandom()));
        return gen.GenerateKeyPair();
    }

    /// <summary>
    /// Loads an EC private key from PEM ("EC PRIVATE KEY" or "PRIVATE KEY"),
    /// or from a bare base64 body like the one shipped with the ZATCA SDK.
    /// </summary>
    public static ECPrivateKeyParameters LoadPrivateKey(string text)
    {
        if (text.Contains("-----BEGIN", StringComparison.Ordinal))
        {
            using var reader = new StringReader(text);
            var obj = new PemReader(reader).ReadObject();
            return obj switch
            {
                AsymmetricCipherKeyPair pair => (ECPrivateKeyParameters)pair.Private,
                ECPrivateKeyParameters key => key,
                _ => throw new FormatException("PEM does not contain an EC private key."),
            };
        }

        var der = Convert.FromBase64String(new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray()));
        try
        {
            return (ECPrivateKeyParameters)PrivateKeyFactory.CreateKey(der);
        }
        catch (Exception)
        {
            // SEC1 "EC PRIVATE KEY" body without PEM armour.
            var pem = "-----BEGIN EC PRIVATE KEY-----\n" + Convert.ToBase64String(der) + "\n-----END EC PRIVATE KEY-----\n";
            return LoadPrivateKey(pem);
        }
    }

    /// <summary>Writes a key (private or public, or a key pair) as PEM.</summary>
    public static string ToPem(object key)
    {
        using var sw = new StringWriter();
        var writer = new PemWriter(sw);
        writer.WriteObject(key);
        writer.Writer.Flush();
        return sw.ToString().Replace("\r\n", "\n");
    }

    /// <summary>Writes a private key as PKCS#8 PEM ("PRIVATE KEY").</summary>
    public static string ToPkcs8Pem(ECPrivateKeyParameters key)
    {
        var info = PrivateKeyInfoFactory.CreatePrivateKeyInfo(key);
        return "-----BEGIN PRIVATE KEY-----\n" + Wrap(Convert.ToBase64String(info.GetEncoded())) + "-----END PRIVATE KEY-----\n";
    }

    internal static string Wrap(string base64)
    {
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < base64.Length; i += 64)
        {
            sb.Append(base64, i, Math.Min(64, base64.Length - i)).Append('\n');
        }
        return sb.ToString();
    }
}
