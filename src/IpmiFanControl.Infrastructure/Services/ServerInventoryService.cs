using IpmiFanControl.Core.Abstractions;
using IpmiFanControl.Core.Dtos;
using IpmiFanControl.Core.Models;
using IpmiFanControl.Core.Options;
using IpmiFanControl.Core.Parsing;
using IpmiFanControl.Core.Services;
using IpmiFanControl.Infrastructure.Data;
using IpmiFanControl.Infrastructure.Dell;
using IpmiFanControl.Infrastructure.Ipmi;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace IpmiFanControl.Infrastructure.Services;

public sealed class ServerInventoryService(
    AppDbContext db,
    ICredentialStore credentialStore,
    ITransportFactory transportFactory,
    DellIdracRedfishAdapter dellAdapter,
    IpmitoolLocator locator,
    ServerLockManager locks,
    IOptions<AppOptions> options)
{
    public async Task<SetupStatusDto> GetSetupStatusAsync(CancellationToken ct = default)
    {
        var verify = await locator.VerifyAsync(options.Value.IpmitoolPath, ct);
        var count = await db.Servers.CountAsync(ct);
        return new SetupStatusDto(
            verify.Ok,
            verify.Path,
            verify.Version,
            options.Value.DefaultTransport,
            options.Value.BindAddress,
            options.Value.Port,
            options.Value.DatabasePath,
            count);
    }

    public async Task SeedSimulatorAsync(CancellationToken ct = default)
    {
        if (!options.Value.SeedSimulatorServers)
        {
            return;
        }

        if (await db.Servers.AnyAsync(ct))
        {
            return;
        }

        var seeds = new[]
        {
            ("sim-r750-verified", "127.0.0.1", "PowerEdge R750 verified write"),
            ("sim-rising", "127.0.0.2", "Rising temps"),
            ("sim-stale", "127.0.0.3", "Stale data"),
            ("sim-disconnected", "127.0.0.4", "Disconnected BMC"),
            ("sim-failwrite", "127.0.0.5", "Failed write"),
            ("sim-unknown-readonly", "127.0.0.6", "Unknown model read-only")
        };

        foreach (var (name, host, _) in seeds)
        {
            await AddServerAsync(new AddServerRequest(name, host, "sim", "sim", TransportMode.Simulator), ct);
        }
    }

    public async Task<IReadOnlyList<FleetServerDto>> ListFleetAsync(string? sort = null, CancellationToken ct = default)
    {
        var servers = await db.Servers.AsNoTracking().ToListAsync(ct);
        var sensors = await db.SensorSnapshots.AsNoTracking().ToListAsync(ct);
        foreach (var s in servers)
        {
            s.LatestSensors = sensors.Where(x => x.ServerId == s.Id).ToList();
        }

        var dtos = servers.Select(s => FleetMapper.ToFleetDto(s)).ToList();
        return sort?.ToLowerInvariant() switch
        {
            "rpm" or "fan" or "fanspeed" => dtos.OrderByDescending(d => d.HighestFanRpm ?? -1).ToList(),
            "temp" or "temperature" => dtos.OrderByDescending(d => d.HottestSensorC ?? -1).ToList(),
            "increase" => dtos.OrderByDescending(d => d.HighestFanRpm ?? -1).ThenByDescending(d => d.HottestSensorC ?? -1).ToList(),
            _ => dtos.OrderBy(d => d.Name).ToList()
        };
    }

    public async Task<ServerDetailDto?> GetServerAsync(Guid id, CancellationToken ct = default)
    {
        var server = await db.Servers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct);
        if (server is null)
        {
            return null;
        }

        var sensors = await db.SensorSnapshots.AsNoTracking().Where(s => s.ServerId == id).ToListAsync(ct);
        var caps = await db.Capabilities.AsNoTracking().Where(c => c.ServerId == id).ToListAsync(ct);
        server.LatestSensors = sensors;
        var stale = IpmiSensorParser.IsStale(server.LastSuccessfulPollUtc, server.StaleAfterSeconds);
        var profiles = server.WriteCapability == WriteCapability.VerifiedWrite || server.PreferredTransport == TransportMode.Simulator
            ? DellProfiles.All
            : DellProfiles.All.Where(p => false).ToList(); // still show documented profiles as info for Dell read-only?

        // Always show documented Dell profiles for Dell servers, but UI disables write when read-only
        if (string.Equals(server.Vendor, "Dell", StringComparison.OrdinalIgnoreCase) ||
            server.PreferredTransport == TransportMode.Simulator)
        {
            profiles = DellProfiles.All;
        }

        return new ServerDetailDto(
            server.Id,
            server.Name,
            server.BmcHost,
            server.Vendor,
            server.Model,
            server.BmcType,
            server.FirmwareVersion,
            server.ServiceTag,
            stale && server.ConnectionState == ConnectionState.Connected ? ConnectionState.Stale : server.ConnectionState,
            server.WriteCapability,
            server.ActiveProfileId,
            server.ActiveProfileLabel,
            server.LastSuccessfulPollUtc,
            stale,
            server.LastError,
            server.LimitsVerified,
            server.SensorMappingsVerified,
            server.InletWarnC,
            server.InletCritC,
            server.CpuWarnC,
            server.CpuCritC,
            server.StaleAfterSeconds,
            server.VerificationWindowSeconds,
            server.PreferredTransport,
            server.UseRedfishForProfiles,
            sensors.Select(s => new SensorDto(s.Name, s.Kind, s.Value, s.Unit, s.Health, s.RawStatus, s.ObservedUtc)).ToList(),
            caps.Select(c => new CapabilityDto(c.Name, c.Supported, c.Source, c.Detail, c.DeterminedUtc)).ToList(),
            profiles.Select(p => new ProfileDto(p.Id, p.Label, p.Description, p.IsOemAutomatic, p.IsRestoreOemAction)).ToList(),
            FleetMapper.BuildWarnings(server, stale, sensors));
    }

    public async Task<ServerDetailDto> AddServerAsync(AddServerRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.BmcHost))
        {
            throw new InvalidOperationException("Name and BMC host are required.");
        }

        if (await db.Servers.AnyAsync(s => s.Name == request.Name, ct))
        {
            throw new InvalidOperationException("A server with that name already exists.");
        }

        var transportMode = request.Transport ??
                            (Enum.TryParse<TransportMode>(options.Value.DefaultTransport, true, out var parsed)
                                ? parsed
                                : TransportMode.Simulator);

        var server = new ManagedServer
        {
            Name = request.Name.Trim(),
            BmcHost = request.BmcHost.Trim(),
            PreferredTransport = transportMode,
            UseRedfishForProfiles = request.UseRedfishForProfiles,
            CredentialKey = $"server:{Guid.NewGuid():N}"
        };

        await credentialStore.SaveAsync(server.CredentialKey, new BmcCredentials
        {
            Username = request.Username,
            Password = request.Password
        }, ct);

        db.Servers.Add(server);
        await db.SaveChangesAsync(ct);

        using var serverLock = await locks.AcquireAsync(server.Id, ct);
        await DiscoverInternalAsync(server.Id, ct);
        return (await GetServerAsync(server.Id, ct))!;
    }

    public async Task<ServerDetailDto?> RediscoverAsync(Guid id, CancellationToken ct = default)
    {
        using var serverLock = await locks.AcquireAsync(id, ct);
        await DiscoverInternalAsync(id, ct);
        return await GetServerAsync(id, ct);
    }

    public async Task<ServerDetailDto?> UpdateLimitsAsync(Guid id, UpdateLimitsRequest request, CancellationToken ct = default)
    {
        var server = await db.Servers.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (server is null)
        {
            return null;
        }

        if (request.InletWarnC is not null) server.InletWarnC = request.InletWarnC;
        if (request.InletCritC is not null) server.InletCritC = request.InletCritC;
        if (request.CpuWarnC is not null) server.CpuWarnC = request.CpuWarnC;
        if (request.CpuCritC is not null) server.CpuCritC = request.CpuCritC;
        if (request.StaleAfterSeconds is not null) server.StaleAfterSeconds = request.StaleAfterSeconds.Value;
        if (request.VerificationWindowSeconds is not null) server.VerificationWindowSeconds = request.VerificationWindowSeconds.Value;
        server.LimitsVerified = request.LimitsVerified;
        server.SensorMappingsVerified = request.SensorMappingsVerified;
        server.UpdatedUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return await GetServerAsync(id, ct);
    }

    public async Task<bool> DeleteServerAsync(Guid id, CancellationToken ct = default)
    {
        var server = await db.Servers.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (server is null)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(server.CredentialKey))
        {
            await credentialStore.DeleteAsync(server.CredentialKey, ct);
        }

        db.Capabilities.RemoveRange(db.Capabilities.Where(c => c.ServerId == id));
        db.SensorSnapshots.RemoveRange(db.SensorSnapshots.Where(s => s.ServerId == id));
        db.SensorHistory.RemoveRange(db.SensorHistory.Where(h => h.ServerId == id));
        db.ProfileAudits.RemoveRange(db.ProfileAudits.Where(a => a.ServerId == id));
        db.Servers.Remove(server);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<HistoryResponseDto> GetHistoryAsync(Guid id, CancellationToken ct = default)
    {
        var since = DateTimeOffset.UtcNow.AddHours(-6);
        var points = await db.SensorHistory.AsNoTracking()
            .Where(h => h.ServerId == id && h.ObservedUtc >= since)
            .OrderBy(h => h.ObservedUtc)
            .Select(h => new HistoryPointDto(h.ObservedUtc, h.SensorName, h.Kind, h.Value, h.Unit))
            .ToListAsync(ct);

        var audits = await db.ProfileAudits.AsNoTracking()
            .Where(a => a.ServerId == id)
            .OrderByDescending(a => a.StartedUtc)
            .Take(50)
            .Select(a => new AuditDto(
                a.Id, a.RequestedProfileLabel, a.PreviousProfileLabel, a.VerifiedProfileLabel,
                a.Status, a.Message, a.RollbackAttempted, a.RollbackConfirmed, a.StartedUtc, a.CompletedUtc))
            .ToListAsync(ct);

        return new HistoryResponseDto(points, audits);
    }

    public async Task ConfigureIpmitoolAsync(SetupIpmitoolRequest request, CancellationToken ct = default)
    {
        options.Value.IpmitoolPath = request.IpmitoolPath;
        var settings = await db.AppSettings.FirstOrDefaultAsync(ct);
        if (settings is null)
        {
            settings = new AppSettingsEntity { Id = 1 };
            db.AppSettings.Add(settings);
        }

        settings.IpmitoolPath = request.IpmitoolPath;
        await db.SaveChangesAsync(ct);
    }

    private async Task DiscoverInternalAsync(Guid serverId, CancellationToken ct)
    {
        var server = await db.Servers.FirstAsync(s => s.Id == serverId, ct);
        var credentials = await credentialStore.GetAsync(server.CredentialKey!, ct)
                          ?? throw new InvalidOperationException("Credentials missing");

        var transport = transportFactory.Get(server.PreferredTransport);
        var discovery = await transport.DiscoverAsync(server, credentials, ct);
        if (!discovery.Success)
        {
            server.ConnectionState = ConnectionState.Disconnected;
            server.LastError = discovery.Error;
            server.LastErrorUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return;
        }

        server.Vendor = discovery.Vendor ?? server.Vendor;
        server.Model = discovery.Model ?? server.Model;
        server.BmcType = discovery.BmcType ?? server.BmcType;
        server.FirmwareVersion = discovery.FirmwareVersion ?? server.FirmwareVersion;
        server.ServiceTag = discovery.ServiceTag ?? server.ServiceTag;
        server.ActiveProfileId = discovery.ActiveProfileId ?? server.ActiveProfileId;
        server.ActiveProfileLabel = discovery.ActiveProfileLabel ?? server.ActiveProfileLabel;
        server.ConnectionState = ConnectionState.Connected;
        server.LastSuccessfulPollUtc = DateTimeOffset.UtcNow;
        server.LastError = null;

        if (server.PreferredTransport != TransportMode.Simulator && server.UseRedfishForProfiles)
        {
            var identity = await dellAdapter.ProbeIdentityAsync(server, credentials, ct);
            server.Model = identity.Model ?? server.Model;
            server.FirmwareVersion = identity.Firmware ?? server.FirmwareVersion;
            server.ServiceTag = identity.ServiceTag ?? server.ServiceTag;
            server.BmcType = identity.BmcType ?? server.BmcType;
            var (profileId, profileLabel) = await dellAdapter.ReadProfileViaRedfishAsync(server, credentials, ct);
            if (profileId is not null)
            {
                server.ActiveProfileId = profileId;
                server.ActiveProfileLabel = profileLabel;
            }
        }

        if (server.PreferredTransport == TransportMode.Simulator)
        {
            var writeCap = discovery.Capabilities.FirstOrDefault(c => c.Name == "thermal_profile_write");
            server.WriteCapability = writeCap is { Supported: true } ? WriteCapability.VerifiedWrite : WriteCapability.ReadOnly;
            // Simulator seeds treat verified servers as limits/mappings verified for demo flows
            if (server.WriteCapability == WriteCapability.VerifiedWrite)
            {
                server.LimitsVerified = true;
                server.SensorMappingsVerified = true;
                server.VerificationWindowSeconds = 10;
            }
        }
        else if (dellAdapter.TryMatch(server, out var reason))
        {
            server.WriteCapability = WriteCapability.VerifiedWrite;
            db.Capabilities.Add(new CapabilityRecord
            {
                ServerId = server.Id,
                Name = "thermal_profile_write",
                Supported = true,
                Source = CapabilitySource.VendorAdapterExactMatch,
                Detail = reason
            });
        }
        else
        {
            server.WriteCapability = WriteCapability.ReadOnly;
            db.Capabilities.Add(new CapabilityRecord
            {
                ServerId = server.Id,
                Name = "thermal_profile_write",
                Supported = false,
                Source = CapabilitySource.VendorAdapterExactMatch,
                Detail = reason
            });
        }

        var oldCaps = db.Capabilities.Where(c => c.ServerId == server.Id && c.Name != "thermal_profile_write");
        db.Capabilities.RemoveRange(oldCaps);
        foreach (var cap in discovery.Capabilities.Where(c => c.Name != "thermal_profile_write"))
        {
            cap.ServerId = server.Id;
            db.Capabilities.Add(cap);
        }

        var oldSensors = db.SensorSnapshots.Where(s => s.ServerId == server.Id);
        db.SensorSnapshots.RemoveRange(oldSensors);
        foreach (var sensor in discovery.Sensors)
        {
            sensor.ServerId = server.Id;
            db.SensorSnapshots.Add(sensor);
        }

        server.UpdatedUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }
}
