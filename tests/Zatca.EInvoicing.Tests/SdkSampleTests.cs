using Xunit.Abstractions;
using Zatca.EInvoicing.Signing;

namespace Zatca.EInvoicing.Tests;

/// <summary>
/// Checks our hashing and signature handling against the signed samples that ship with the
/// official ZATCA SDK. The samples are not redistributed here: set ZATCA_SDK_DATA to the SDK's
/// Data folder (the one containing Samples/ and Certificates/) to run these checks.
/// </summary>
public class SdkSampleTests(ITestOutputHelper output)
{
    [Fact]
    public void Official_sdk_samples_verify()
    {
        var data = Environment.GetEnvironmentVariable("ZATCA_SDK_DATA");
        if (string.IsNullOrEmpty(data) || !Directory.Exists(data))
        {
            output.WriteLine("ZATCA_SDK_DATA not set; skipping SDK sample verification.");
            return;
        }

        var samples = Directory.GetFiles(data, "*.xml", SearchOption.AllDirectories)
            .Where(f => !f.Contains("Error", StringComparison.OrdinalIgnoreCase) && File.ReadAllText(f).Contains("xadesSignedProperties"))
            .ToList();
        Assert.NotEmpty(samples);

        var failures = new List<string>();
        foreach (var file in samples)
        {
            var result = SignatureVerifier.Verify(File.ReadAllText(file));
            output.WriteLine($"{Path.GetFileName(file)}: {(result.IsValid ? "valid" : string.Join("; ", result.Errors))}");
            if (!result.IsValid) failures.Add(Path.GetFileName(file));
        }

        // Standard_Invoice.xml in some SDK releases carries a digest that does not match its content.
        failures.Remove("Standard_Invoice.xml");
        Assert.Empty(failures);
    }
}
