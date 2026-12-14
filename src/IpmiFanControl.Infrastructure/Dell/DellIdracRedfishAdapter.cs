using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using IpmiFanControl.Core.Abstractions;
using IpmiFanControl.Core.Models;
using IpmiFanControl.Core.Options;
using IpmiFanControl.Infrastructure.Ipmi;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IpmiFanControl.Infrastructure.Dell;

/// <summary>
/// Verified Dell iDRAC9 Redfish thermal profile adapter.
/// Write support is enabled only for exact model + firmware matches configured in options.
/// Vendor name alone never grants write capability.
/// Documented attribute: ThermalSettings.1.ThermalProfile via DellAttributes.
/// </summary>
public sealed class DellIdracRedfishAdapter : IVendorWriteAdapter
{
    private readonly AppOptions _options;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<DellIdracRedfishAdapter> _logger;

    public DellIdracRedfishAdapter(
        IOptions<AppOptions> options,
        IHttpClientFactory httpClientFactory,
        ILogger<DellIdracRedfishAdapter> logger)
    {
        _options = options.Value;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public string VendorName => "Dell";

    public bool TryMatch(ManagedServer server, out string reason)
    {
        if (string.IsNullOrWhiteSpace(server.Vendor) ||
            !server.Vendor.Contains("Dell", StringComparison.OrdinalIgnoreCase))
        {
            reason = "Vendor is not Dell";
            return false;
        }

        if (string.IsNullOrWhiteSpace(server.Model))
        {
            reason = "Model unknown — staying read-only until exact model is discovered";
            return false;
        }

        var allowed = _options.Dell.AllowedModels
            .Any(m => server.Model.Equals(m, StringComparison.OrdinalIgnoreCase));
        if (!allowed)
        {
            reason = $"Model '{server.Model}' is not in the verified allow-list";
            return false;
        }

        if (string.IsNullOrWhiteSpace(server.FirmwareVersion))
        {
            reason = "Firmware unknown — staying read-only until firmware is discovered";
            return false;
        }

        if (!FirmwareAtLeast(server.FirmwareVersion, _options.Dell.MinimumFirmware))
        {
            reason = $"Firmware '{server.FirmwareVersion}' is below verified minimum '{_options.Dell.MinimumFirmware}'";
            return false;
        }

        reason = $"Exact match: {server.Model} / iDRAC {server.FirmwareVersion}";
        return true;
    }

    public IReadOnlyList<CoolingProfileDefinition> GetDocumentedProfiles(ManagedServer server) => DellProfiles.All;

    public async Task<ProfileApplyResult> ApplyViaRedfishAsync(
        ManagedServer server,
        BmcCredentials credentials,
        CoolingProfileDefinition profile,
        CancellationToken ct = default)
    {
        if (!TryMatch(server, out var reason))
        {
            return new ProfileApplyResult { Success = false, Error = $"Write refused: {reason}" };
        }

        try
        {
            var client = CreateClient(server, credentials);
            var uri = "/redfish/v1/Managers/iDRAC.Embedded.1/Oem/Dell/DellAttributes/System.Embedded.1";
            var body = new
            {
                Attributes = new Dictionary<string, string>
                {
                    ["ThermalSettings.1.ThermalProfile"] = profile.VendorValue
                }
            };

            using var request = new HttpRequestMessage(HttpMethod.Patch, uri)
            {
                Content = JsonContent.Create(body)
            };
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            _logger.LogInformation("PATCH Dell thermal profile on {Host} -> {Profile}", server.BmcHost, profile.VendorValue);
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                var err = await response.Content.ReadAsStringAsync(ct);
                return new ProfileApplyResult
                {
                    Success = false,
                    Error = $"Redfish PATCH failed ({(int)response.StatusCode}): {Trim(err)}"
                };
            }

            var readback = await ReadProfileViaRedfishAsync(server, credentials, ct);
            return new ProfileApplyResult
            {
                Success = readback.Id is not null &&
                          (readback.Id.Equals(profile.Id, StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(readback.Label, profile.VendorValue, StringComparison.OrdinalIgnoreCase)),
                ReadbackProfileId = readback.Id,
                ReadbackProfileLabel = readback.Label,
                Error = readback.Id is null ? "Profile applied but readback failed" : null
            };
        }
        catch (Exception ex)
        {
            return new ProfileApplyResult { Success = false, Error = ex.Message };
        }
    }

    public async Task<(string? Id, string? Label)> ReadProfileViaRedfishAsync(
        ManagedServer server,
        BmcCredentials credentials,
        CancellationToken ct = default)
    {
        try
        {
            var client = CreateClient(server, credentials);
            var uri =
                "/redfish/v1/Managers/iDRAC.Embedded.1/Oem/Dell/DellAttributes/System.Embedded.1?$select=Attributes/ThermalSettings.1.ThermalProfile";
            using var response = await client.GetAsync(uri, ct);
            if (!response.IsSuccessStatusCode)
            {
                return (null, null);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("Attributes", out var attrs) ||
                !attrs.TryGetProperty("ThermalSettings.1.ThermalProfile", out var profileEl))
            {
                return (null, null);
            }

            var value = profileEl.GetString();
            if (string.IsNullOrWhiteSpace(value))
            {
                return (null, null);
            }

            var match = DellProfiles.Find(value);
            return match is null ? (value, value) : (match.Id, match.Label);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed reading Dell thermal profile from {Host}", server.BmcHost);
            return (null, null);
        }
    }

    public async Task<(string? Model, string? Firmware, string? ServiceTag, string? BmcType)> ProbeIdentityAsync(
        ManagedServer server,
        BmcCredentials credentials,
        CancellationToken ct = default)
    {
        try
        {
            var client = CreateClient(server, credentials);
            using var sys = await client.GetAsync("/redfish/v1/Systems/System.Embedded.1", ct);
            using var mgr = await client.GetAsync("/redfish/v1/Managers/iDRAC.Embedded.1", ct);

            string? model = null, serviceTag = null, firmware = null, bmcType = null;
            if (sys.IsSuccessStatusCode)
            {
                await using var stream = await sys.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                model = doc.RootElement.TryGetProperty("Model", out var m) ? m.GetString() : null;
                serviceTag = doc.RootElement.TryGetProperty("SerialNumber", out var s) ? s.GetString() : null;
            }

            if (mgr.IsSuccessStatusCode)
            {
                await using var stream = await mgr.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                firmware = doc.RootElement.TryGetProperty("FirmwareVersion", out var f) ? f.GetString() : null;
                bmcType = doc.RootElement.TryGetProperty("Model", out var bm) ? bm.GetString() : "iDRAC";
            }

            return (model, firmware, serviceTag, bmcType);
        }
        catch
        {
            return (null, null, null, null);
        }
    }

    private HttpClient CreateClient(ManagedServer server, BmcCredentials credentials)
    {
        var client = _httpClientFactory.CreateClient("dell-redfish");
        var scheme = _options.Dell.RequireHttps ? "https" : "http";
        client.BaseAddress = new Uri($"{scheme}://{server.BmcHost}");
        var token = Convert.ToBase64String(Encoding.ASCII.GetBytes($"{credentials.Username}:{credentials.Password}"));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", token);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    public static bool FirmwareAtLeast(string actual, string minimum)
    {
        var a = ParseFirmware(actual);
        var m = ParseFirmware(minimum);
        for (var i = 0; i < Math.Max(a.Length, m.Length); i++)
        {
            var av = i < a.Length ? a[i] : 0;
            var mv = i < m.Length ? m[i] : 0;
            if (av != mv)
            {
                return av > mv;
            }
        }

        return true;
    }

    private static int[] ParseFirmware(string value) =>
        value.Split(['.', '-', '_'], StringSplitOptions.RemoveEmptyEntries)
            .Select(p => int.TryParse(new string(p.TakeWhile(char.IsDigit).ToArray()), out var n) ? n : 0)
            .ToArray();

    private static string Trim(string s) => s.Length <= 300 ? s : s[..300];
}
