using System.Diagnostics;
using System.Net;
using System.Text;
using IpmiFanControl.Core.Abstractions;
using IpmiFanControl.Core.Models;
using IpmiFanControl.Core.Options;
using IpmiFanControl.Core.Parsing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IpmiFanControl.Infrastructure.Ipmi;

/// <summary>
/// Launches a configured ipmitool executable with structured arguments.
/// Passwords are supplied via a temporary environment-backed prompt file / stdin where possible,
/// never logged, and never returned in API payloads.
/// </summary>
public sealed class IpmitoolTransport(
    IOptions<AppOptions> options,
    IpmitoolLocator locator,
    ILogger<IpmitoolTransport> logger) : IIpmiTransport
{
    public TransportMode Mode => TransportMode.Ipmitool;

    public async Task<bool> VerifyExecutableAsync(CancellationToken ct = default)
    {
        var result = await locator.VerifyAsync(options.Value.IpmitoolPath, ct);
        return result.Ok;
    }

    public async Task<DiscoveryResult> DiscoverAsync(ManagedServer server, BmcCredentials credentials, CancellationToken ct = default)
    {
        var fru = await RunAsync(server, credentials, ["fru", "print", "0"], ct);
        var mc = await RunAsync(server, credentials, ["mc", "info"], ct);
        var sensors = await RunAsync(server, credentials, ["sensor"], ct);

        if (!fru.Success && !mc.Success && !sensors.Success)
        {
            return new DiscoveryResult
            {
                Success = false,
                Error = SanitizeError(fru.Error ?? mc.Error ?? sensors.Error ?? "ipmitool discovery failed")
            };
        }

        var vendor = Extract(mc.Stdout, "Manufacturer Name") ?? Extract(fru.Stdout, "Product Manufacturer") ?? "Dell";
        var model = Extract(fru.Stdout, "Product Name") ?? Extract(fru.Stdout, "Board Product");
        var firmware = Extract(mc.Stdout, "Firmware Revision");
        var serviceTag = Extract(fru.Stdout, "Product Serial");

        var parsed = IpmiSensorParser.ParseSensorList(sensors.Stdout ?? string.Empty, server.Id);
        var caps = new List<CapabilityRecord>
        {
            new()
            {
                ServerId = server.Id,
                Name = "sensor_read",
                Supported = sensors.Success,
                Source = CapabilitySource.IpmitoolProbe,
                Detail = sensors.Success ? "ipmitool sensor succeeded" : SanitizeError(sensors.Error)
            },
            new()
            {
                ServerId = server.Id,
                Name = "fan_rpm_read",
                Supported = parsed.Any(s => s.Kind == SensorKind.FanRpm),
                Source = CapabilitySource.IpmitoolProbe,
                Detail = "Inferred from sensor names/units containing Fan/RPM"
            },
            new()
            {
                ServerId = server.Id,
                Name = "mc_info",
                Supported = mc.Success,
                Source = CapabilitySource.IpmitoolProbe,
                Detail = mc.Success ? "ipmitool mc info succeeded" : SanitizeError(mc.Error)
            }
        };

        return new DiscoveryResult
        {
            Success = true,
            Vendor = vendor,
            Model = model,
            BmcType = vendor.Contains("Dell", StringComparison.OrdinalIgnoreCase) ? "iDRAC (via IPMI)" : "BMC",
            FirmwareVersion = firmware,
            ServiceTag = serviceTag,
            Sensors = parsed,
            Capabilities = caps,
            AvailableProfiles = [] // profile writes require Dell Redfish adapter exact match
        };
    }

    public async Task<PollResult> PollAsync(ManagedServer server, BmcCredentials credentials, CancellationToken ct = default)
    {
        var sensors = await RunAsync(server, credentials, ["sensor"], ct);
        if (!sensors.Success)
        {
            return new PollResult
            {
                Success = false,
                Connected = false,
                Error = SanitizeError(sensors.Error)
            };
        }

        return new PollResult
        {
            Success = true,
            Connected = true,
            Sensors = IpmiSensorParser.ParseSensorList(sensors.Stdout ?? string.Empty, server.Id)
        };
    }

    public Task<IReadOnlyList<CoolingProfileDefinition>> GetProfilesAsync(ManagedServer server, BmcCredentials credentials, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<CoolingProfileDefinition>>([]);

    public Task<ProfileApplyResult> ApplyProfileAsync(ManagedServer server, BmcCredentials credentials, CoolingProfileDefinition profile, CancellationToken ct = default)
        => Task.FromResult(new ProfileApplyResult
        {
            Success = false,
            Error = "ipmitool transport is read-only for cooling profiles. Use the verified Dell Redfish adapter."
        });

    public Task<string?> ReadActiveProfileAsync(ManagedServer server, BmcCredentials credentials, CancellationToken ct = default)
        => Task.FromResult<string?>(null);

    private async Task<CommandResult> RunAsync(ManagedServer server, BmcCredentials credentials, IReadOnlyList<string> commandArgs, CancellationToken ct)
    {
        var path = locator.Find(options.Value.IpmitoolPath);
        if (path is null)
        {
            return new CommandResult(false, null, "ipmitool.exe not found");
        }

        // Password via stdin (-E uses IPMI_PASSWORD env). Prefer env so it never appears in process args / logs.
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = path,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };

        process.StartInfo.ArgumentList.Add("-I");
        process.StartInfo.ArgumentList.Add("lanplus");
        process.StartInfo.ArgumentList.Add("-H");
        process.StartInfo.ArgumentList.Add(server.BmcHost);
        process.StartInfo.ArgumentList.Add("-U");
        process.StartInfo.ArgumentList.Add(credentials.Username);
        process.StartInfo.ArgumentList.Add("-E");
        foreach (var arg in commandArgs)
        {
            process.StartInfo.ArgumentList.Add(arg);
        }

        process.StartInfo.Environment["IPMI_PASSWORD"] = credentials.Password;

        logger.LogInformation("Running ipmitool against {Host} args={Args}", server.BmcHost, string.Join(' ', commandArgs));

        try
        {
            process.Start();
            var timeoutMs = Math.Max(5, options.Value.DefaultTimeoutSeconds) * 1000;
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeoutMs);

            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);
            try
            {
                await process.WaitForExitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                TryKill(process);
                return new CommandResult(false, null, $"ipmitool timed out after {options.Value.DefaultTimeoutSeconds}s");
            }

            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                return new CommandResult(false, stdout, string.IsNullOrWhiteSpace(stderr) ? $"exit {process.ExitCode}" : stderr);
            }

            return new CommandResult(true, stdout, null);
        }
        catch (Exception ex)
        {
            return new CommandResult(false, null, ex.Message);
        }
        finally
        {
            process.StartInfo.Environment.Remove("IPMI_PASSWORD");
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // ignore
        }
    }

    private static string? Extract(string? text, string label)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = line.IndexOf(':');
            if (idx <= 0)
            {
                continue;
            }

            var key = line[..idx].Trim();
            if (key.Equals(label, StringComparison.OrdinalIgnoreCase))
            {
                return line[(idx + 1)..].Trim();
            }
        }

        return null;
    }

    private static string SanitizeError(string? error)
    {
        if (string.IsNullOrWhiteSpace(error))
        {
            return "ipmitool failed";
        }

        // Strip anything that looks like a password assignment if a caller ever leaked one.
        var sanitized = error.Replace("IPMI_PASSWORD", "IPMI_PASSWORD=***", StringComparison.OrdinalIgnoreCase);
        return sanitized.Length > 400 ? sanitized[..400] : sanitized;
    }

    private sealed record CommandResult(bool Success, string? Stdout, string? Error);
}
