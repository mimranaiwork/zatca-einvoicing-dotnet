using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Zatca.EInvoicing.Signing;

namespace Zatca.EInvoicing.Api;

/// <summary>ZATCA Fatoora environments.</summary>
public enum ZatcaEnvironment
{
    /// <summary>Developer portal sandbox. Open to everyone; the OTP is always 123345.</summary>
    Sandbox,

    /// <summary>Simulation environment. Needs an OTP from the Fatoora simulation portal.</summary>
    Simulation,

    /// <summary>Production ("core").</summary>
    Production,
}

/// <summary>Username/password pair returned by the CSID endpoints and used for Basic authentication.</summary>
public sealed record ZatcaCredentials(string BinarySecurityToken, string Secret)
{
    /// <summary>The certificate inside the token.</summary>
    public ZatcaCertificate Certificate => ZatcaCertificate.Load(BinarySecurityToken);
}

public sealed record CsidResponse
{
    [JsonPropertyName("requestID")] public long RequestId { get; init; }
    [JsonPropertyName("dispositionMessage")] public string? DispositionMessage { get; init; }
    [JsonPropertyName("binarySecurityToken")] public string? BinarySecurityToken { get; init; }
    [JsonPropertyName("secret")] public string? Secret { get; init; }
    [JsonPropertyName("errors")] public JsonElement? Errors { get; init; }

    public ZatcaCredentials ToCredentials() =>
        new(BinarySecurityToken ?? throw new InvalidOperationException("No binarySecurityToken in response."),
            Secret ?? throw new InvalidOperationException("No secret in response."));
}

public sealed record ValidationMessage
{
    [JsonPropertyName("type")] public string? Type { get; init; }
    [JsonPropertyName("code")] public string? Code { get; init; }
    [JsonPropertyName("category")] public string? Category { get; init; }
    [JsonPropertyName("message")] public string? Message { get; init; }
    [JsonPropertyName("status")] public string? Status { get; init; }

    public override string ToString() => $"{Code}: {Message}";
}

public sealed record ValidationResults
{
    [JsonPropertyName("infoMessages")] public List<ValidationMessage> InfoMessages { get; init; } = [];
    [JsonPropertyName("warningMessages")] public List<ValidationMessage> WarningMessages { get; init; } = [];
    [JsonPropertyName("errorMessages")] public List<ValidationMessage> ErrorMessages { get; init; } = [];
    [JsonPropertyName("status")] public string? Status { get; init; }
}

public sealed record InvoiceResponse
{
    [JsonPropertyName("validationResults")] public ValidationResults? ValidationResults { get; init; }
    [JsonPropertyName("reportingStatus")] public string? ReportingStatus { get; init; }
    [JsonPropertyName("clearanceStatus")] public string? ClearanceStatus { get; init; }

    /// <summary>For clearance: the invoice as cleared and stamped by ZATCA (base64 XML). Share this one with the buyer.</summary>
    [JsonPropertyName("clearedInvoice")] public string? ClearedInvoice { get; init; }

    [JsonIgnore] public HttpStatusCode StatusCode { get; init; }

    /// <summary>True for REPORTED/CLEARED (with or without warnings).</summary>
    [JsonIgnore]
    public bool Accepted => StatusCode is HttpStatusCode.OK or HttpStatusCode.Accepted &&
                            (ReportingStatus ?? ClearanceStatus) is "REPORTED" or "CLEARED" or null &&
                            ValidationResults?.Status is not "ERROR";

    [JsonIgnore]
    public string? ClearedInvoiceXml => ClearedInvoice is null ? null : Encoding.UTF8.GetString(Convert.FromBase64String(ClearedInvoice));
}

/// <summary>Raised when ZATCA answers with an error that is not an invoice validation result (for example 401 or 500).</summary>
public sealed class ZatcaApiException(HttpStatusCode status, string body)
    : Exception($"ZATCA API returned {(int)status} {status}: {body}")
{
    public HttpStatusCode StatusCode { get; } = status;
    public string Body { get; } = body;
}

/// <summary>
/// Client for the ZATCA Fatoora e-invoicing APIs: onboarding (compliance and production CSIDs),
/// compliance checks, reporting (simplified invoices) and clearance (standard invoices).
/// </summary>
public sealed class ZatcaClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;

    public ZatcaClient(HttpClient http, ZatcaEnvironment environment)
    {
        _http = http;
        Environment = environment;
        _http.BaseAddress ??= new Uri(BaseUrl(environment));
    }

    public ZatcaClient(ZatcaEnvironment environment) : this(new HttpClient(), environment)
    {
    }

    public ZatcaEnvironment Environment { get; }

    public static string BaseUrl(ZatcaEnvironment env) => env switch
    {
        ZatcaEnvironment.Sandbox => "https://gw-fatoora.zatca.gov.sa/e-invoicing/developer-portal/",
        ZatcaEnvironment.Simulation => "https://gw-fatoora.zatca.gov.sa/e-invoicing/simulation/",
        _ => "https://gw-fatoora.zatca.gov.sa/e-invoicing/core/",
    };

    /// <summary>Step 1 of onboarding: exchange a CSR and OTP for a compliance CSID.</summary>
    public Task<CsidResponse> RequestComplianceCsidAsync(string csrBase64, string otp, CancellationToken ct = default)
    {
        var req = NewRequest(HttpMethod.Post, "compliance", new { csr = csrBase64 });
        req.Headers.Add("OTP", otp);
        return SendCsidAsync(req, ct);
    }

    /// <summary>Step 2 of onboarding: submit sample documents signed with the compliance CSID.</summary>
    public Task<InvoiceResponse> CheckComplianceAsync(ZatcaCredentials compliance, SignedInvoice invoice, CancellationToken ct = default)
    {
        var req = NewRequest(HttpMethod.Post, "compliance/invoices", InvoiceBody(invoice));
        Authenticate(req, compliance);
        return SendInvoiceAsync(req, ct);
    }

    /// <summary>Step 3 of onboarding: exchange the compliance CSID for a production CSID.</summary>
    public Task<CsidResponse> RequestProductionCsidAsync(ZatcaCredentials compliance, long complianceRequestId, CancellationToken ct = default)
    {
        var req = NewRequest(HttpMethod.Post, "production/csids", new { compliance_request_id = complianceRequestId.ToString() });
        Authenticate(req, compliance);
        return SendCsidAsync(req, ct);
    }

    /// <summary>Renews a production CSID with a new CSR and OTP.</summary>
    public Task<CsidResponse> RenewProductionCsidAsync(ZatcaCredentials production, string csrBase64, string otp, CancellationToken ct = default)
    {
        var req = NewRequest(HttpMethod.Patch, "production/csids", new { csr = csrBase64 });
        req.Headers.Add("OTP", otp);
        Authenticate(req, production);
        return SendCsidAsync(req, ct);
    }

    /// <summary>Reports a simplified (B2C) invoice. Must happen within 24 hours of issuing it.</summary>
    public Task<InvoiceResponse> ReportAsync(ZatcaCredentials production, SignedInvoice invoice, CancellationToken ct = default)
    {
        var req = NewRequest(HttpMethod.Post, "invoices/reporting/single", InvoiceBody(invoice));
        req.Headers.Add("Clearance-Status", "0");
        Authenticate(req, production);
        return SendInvoiceAsync(req, ct);
    }

    /// <summary>Clears a standard (B2B) invoice. Share <see cref="InvoiceResponse.ClearedInvoiceXml"/> with the buyer.</summary>
    public Task<InvoiceResponse> ClearAsync(ZatcaCredentials production, SignedInvoice invoice, CancellationToken ct = default)
    {
        var req = NewRequest(HttpMethod.Post, "invoices/clearance/single", InvoiceBody(invoice));
        req.Headers.Add("Clearance-Status", "1");
        Authenticate(req, production);
        return SendInvoiceAsync(req, ct);
    }

    private static object InvoiceBody(SignedInvoice invoice) => new
    {
        invoiceHash = invoice.InvoiceHash,
        uuid = invoice.Uuid.ToString(),
        invoice = invoice.XmlBase64,
    };

    private static HttpRequestMessage NewRequest(HttpMethod method, string path, object body)
    {
        var req = new HttpRequestMessage(method, path)
        {
            Content = JsonContent.Create(body, options: Json),
        };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Add("Accept-Version", "V2");
        req.Headers.Add("Accept-Language", "en");
        return req;
    }

    private static void Authenticate(HttpRequestMessage req, ZatcaCredentials creds)
    {
        var raw = Encoding.UTF8.GetBytes($"{creds.BinarySecurityToken}:{creds.Secret}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(raw));
    }

    private async Task<CsidResponse> SendCsidAsync(HttpRequestMessage req, CancellationToken ct)
    {
        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        var body = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode)
        {
            throw new ZatcaApiException(res.StatusCode, body);
        }
        return JsonSerializer.Deserialize<CsidResponse>(body, Json)
               ?? throw new ZatcaApiException(res.StatusCode, body);
    }

    private async Task<InvoiceResponse> SendInvoiceAsync(HttpRequestMessage req, CancellationToken ct)
    {
        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        var body = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        // 200 = accepted, 202 = accepted with warnings, 400 = rejected with validation results.
        if (res.StatusCode is HttpStatusCode.OK or HttpStatusCode.Accepted or HttpStatusCode.BadRequest)
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<InvoiceResponse>(body, Json);
                if (parsed?.ValidationResults is not null || parsed?.ReportingStatus is not null || parsed?.ClearanceStatus is not null)
                {
                    return parsed with { StatusCode = res.StatusCode };
                }
            }
            catch (JsonException)
            {
                // fall through
            }
        }

        throw new ZatcaApiException(res.StatusCode, body);
    }
}
