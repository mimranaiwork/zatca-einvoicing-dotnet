using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

namespace Zatca.EInvoicing.Signing;

/// <summary>
/// Creates a self-signed secp256k1 certificate for offline development and tests.
/// ZATCA will not accept invoices signed with it; use a CSID from the compliance API for that.
/// </summary>
public static class TestCertificate
{
    public static (ZatcaCertificate Certificate, ECPrivateKeyParameters PrivateKey) Create(
        string commonName = "Test EGS Unit", AsymmetricCipherKeyPair? keys = null)
    {
        keys ??= EcKeys.Generate();
        var issuer = new X509Name("DC=test, DC=zatca, CN=Local-Test-CA");
        var subject = new X509Name($"C=SA, O=Test Org, CN={commonName}");

        var gen = new X509V3CertificateGenerator();
        gen.SetSerialNumber(new BigInteger(64, new SecureRandom()).Abs().Add(BigInteger.One));
        gen.SetIssuerDN(issuer);
        gen.SetSubjectDN(subject);
        gen.SetNotBefore(DateTime.UtcNow.AddDays(-1));
        gen.SetNotAfter(DateTime.UtcNow.AddYears(1));
        gen.SetPublicKey(keys.Public);

        var cert = gen.Generate(new Asn1SignatureFactory("SHA256WITHECDSA", keys.Private));
        return (ZatcaCertificate.FromDer(cert.GetEncoded()), (ECPrivateKeyParameters)keys.Private);
    }
}
