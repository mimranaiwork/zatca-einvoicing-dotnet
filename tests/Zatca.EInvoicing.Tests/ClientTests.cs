using System.Net;
using System.Text;
using System.Text.Json;
using Zatca.EInvoicing.Api;
using Zatca.EInvoicing.Signing;

namespace Zatca.EInvoicing.Tests;

public class ClientTests
{
    private sealed class FakeHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            RequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static readonly ZatcaCredentials Creds = new("dG9rZW4=", "s3cret");

    [Fact]
    public async Task Compliance_csid_sends_otp_and_csr()
    {
        var handler = new FakeHandler(HttpStatusCode.OK,
            """{"requestID":1234567890123,"dispositionMessage":"ISSUED","binarySecurityToken":"abc","secret":"xyz"}""");
        var client = new ZatcaClient(new HttpClient(handler), ZatcaEnvironment.Sandbox);

        var res = await client.RequestComplianceCsidAsync("Q1NS", "123345");

        Assert.Equal("https://gw-fatoora.zatca.gov.sa/e-invoicing/developer-portal/compliance", handler.Request!.RequestUri!.ToString());
        Assert.Equal("123345", handler.Request.Headers.GetValues("OTP").Single());
        Assert.Equal("V2", handler.Request.Headers.GetValues("Accept-Version").Single());
        Assert.Equal("Q1NS", JsonDocument.Parse(handler.RequestBody!).RootElement.GetProperty("csr").GetString());
        Assert.Equal(1234567890123, res.RequestId);
        Assert.Equal(new ZatcaCredentials("abc", "xyz"), res.ToCredentials());
    }

    [Fact]
    public async Task Reporting_sends_invoice_with_basic_auth()
    {
        var handler = new FakeHandler(HttpStatusCode.OK,
            """{"validationResults":{"infoMessages":[{"type":"INFO","code":"XSD_ZATCA_VALID","category":"XSD validation","message":"Complied with UBL 2.1 standards","status":"PASS"}],"warningMessages":[],"errorMessages":[],"status":"PASS"},"reportingStatus":"REPORTED"}""");
        var client = new ZatcaClient(new HttpClient(handler), ZatcaEnvironment.Simulation);
        var (cert, key) = TestCertificate.Create();
        var signed = new InvoiceSigner(cert, key).Sign(SampleInvoices.Simplified());

        var res = await client.ReportAsync(Creds, signed);

        Assert.True(res.Accepted);
        Assert.Equal("REPORTED", res.ReportingStatus);
        Assert.EndsWith("/simulation/invoices/reporting/single", handler.Request!.RequestUri!.ToString());
        Assert.Equal("Basic", handler.Request.Headers.Authorization!.Scheme);
        Assert.Equal("dG9rZW4=:s3cret", Encoding.UTF8.GetString(Convert.FromBase64String(handler.Request.Headers.Authorization.Parameter!)));

        var body = JsonDocument.Parse(handler.RequestBody!).RootElement;
        Assert.Equal(signed.InvoiceHash, body.GetProperty("invoiceHash").GetString());
        Assert.Equal(signed.Uuid.ToString(), body.GetProperty("uuid").GetString());
        Assert.Equal(signed.Xml, Encoding.UTF8.GetString(Convert.FromBase64String(body.GetProperty("invoice").GetString()!)));
    }

    [Fact]
    public async Task Rejected_invoice_returns_errors_instead_of_throwing()
    {
        var handler = new FakeHandler(HttpStatusCode.BadRequest,
            """{"validationResults":{"infoMessages":[],"warningMessages":[],"errorMessages":[{"type":"ERROR","code":"invalid-invoice-hash","category":"INVOICE_HASHING_ERRORS","message":"The invoice hash API body does not match the (calculated) Hash of the XML","status":"ERROR"}],"status":"ERROR"},"clearanceStatus":"NOT_CLEARED"}""");
        var client = new ZatcaClient(new HttpClient(handler), ZatcaEnvironment.Sandbox);
        var (cert, key) = TestCertificate.Create();
        var signed = new InvoiceSigner(cert, key).Sign(SampleInvoices.Standard());

        var res = await client.ClearAsync(Creds, signed);

        Assert.False(res.Accepted);
        Assert.Equal("invalid-invoice-hash", res.ValidationResults!.ErrorMessages.Single().Code);
        Assert.Equal("1", handler.Request!.Headers.GetValues("Clearance-Status").Single());
    }

    [Fact]
    public async Task Unauthorized_throws()
    {
        var handler = new FakeHandler(HttpStatusCode.Unauthorized, "");
        var client = new ZatcaClient(new HttpClient(handler), ZatcaEnvironment.Sandbox);

        var ex = await Assert.ThrowsAsync<ZatcaApiException>(() => client.RequestProductionCsidAsync(Creds, 1));
        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
    }
}
