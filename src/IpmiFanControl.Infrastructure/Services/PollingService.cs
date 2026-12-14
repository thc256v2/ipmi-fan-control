using IpmiFanControl.Core.Abstractions;
using IpmiFanControl.Core.Models;
using IpmiFanControl.Core.Options;
using IpmiFanControl.Core.Parsing;
using IpmiFanControl.Core.Services;
using IpmiFanControl.Infrastructure.Data;
using IpmiFanControl.Infrastructure.Dell;
using IpmiFanControl.Infrastructure.Ipmi;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IpmiFanControl.Infrastructure.Services;

public sealed class PollingService(
    IServiceScopeFactory scopeFactory,
    ICredentialStore credentialStore,
    ITransportFactory transportFactory,
    DellIdracRedfishAdapter dellAdapter,
    ServerLockManager locks,
    ProfileChangeService profileChangeService,
    IOptions<AppOptions> options,
    ILogger<PollingService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await profileChangeService.ReconcileInterruptedAsync(stoppingToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Startup profile reconciliation failed");
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PollAllAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Polling loop error");
            }

            var delay = Math.Max(5, options.Value.PollIntervalSeconds);
            await Task.Delay(TimeSpan.FromSeconds(delay), stoppingToken);
        }
    }

    private async Task PollAllAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var servers = await db.Servers.AsNoTracking().ToListAsync(ct);

        foreach (var server in servers)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var serverLock = await locks.AcquireAsync(server.Id, ct);
                await PollOneAsync(server.Id, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Poll failed for {Server}", server.Name);
            }
        }
    }

    private async Task PollOneAsync(Guid serverId, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var server = await db.Servers.FirstOrDefaultAsync(s => s.Id == serverId, ct);
        if (server is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(server.CredentialKey))
        {
            return;
        }

        var credentials = await credentialStore.GetAsync(server.CredentialKey, ct);
        if (credentials is null)
        {
            server.ConnectionState = ConnectionState.Error;
            server.LastError = "Credentials missing";
            server.LastErrorUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return;
        }

        var transport = transportFactory.Get(server.PreferredTransport);
        var poll = await transport.PollAsync(server, credentials, ct);

        if (!poll.Success)
        {
            server.ConnectionState = ConnectionState.Disconnected;
            server.LastError = poll.Error;
            server.LastErrorUtc = DateTimeOffset.UtcNow;
            server.UpdatedUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);

            // Retry unconfirmed rollbacks when connectivity returns later — mark for next success path
            return;
        }

        server.ConnectionState = ConnectionState.Connected;
        server.LastSuccessfulPollUtc = DateTimeOffset.UtcNow;
        server.LastError = null;
        if (!string.IsNullOrWhiteSpace(poll.ActiveProfileId))
        {
            server.ActiveProfileId = poll.ActiveProfileId;
            server.ActiveProfileLabel = poll.ActiveProfileLabel;
        }
        else if (server.UseRedfishForProfiles && server.PreferredTransport != TransportMode.Simulator)
        {
            var (id, label) = await dellAdapter.ReadProfileViaRedfishAsync(server, credentials, ct);
            if (id is not null)
            {
                server.ActiveProfileId = id;
                server.ActiveProfileLabel = label;
            }
        }

        // Refresh write capability from exact match rules (never vendor-name alone)
        if (server.PreferredTransport == TransportMode.Simulator)
        {
            // simulator sets capability at discovery; keep existing
        }
        else if (dellAdapter.TryMatch(server, out var matchReason))
        {
            server.WriteCapability = WriteCapability.VerifiedWrite;
            await UpsertCapability(db, server.Id, "thermal_profile_write", true, CapabilitySource.VendorAdapterExactMatch, matchReason);
        }
        else
        {
            server.WriteCapability = WriteCapability.ReadOnly;
            await UpsertCapability(db, server.Id, "thermal_profile_write", false, CapabilitySource.VendorAdapterExactMatch, matchReason);
        }

        var existing = await db.SensorSnapshots.Where(s => s.ServerId == server.Id).ToListAsync(ct);
        db.SensorSnapshots.RemoveRange(existing);
        foreach (var sensor in poll.Sensors)
        {
            sensor.ServerId = server.Id;
            db.SensorSnapshots.Add(sensor);
            if (sensor.Kind is SensorKind.Cpu or SensorKind.Inlet or SensorKind.Exhaust or SensorKind.FanRpm)
            {
                db.SensorHistory.Add(new SensorHistoryPoint
                {
                    ServerId = server.Id,
                    SensorName = sensor.Name,
                    Kind = sensor.Kind,
                    Value = sensor.Value,
                    Unit = sensor.Unit,
                    ObservedUtc = sensor.ObservedUtc
                });
            }
        }

        // Retry unconfirmed rollback if any
        var unconfirmed = await db.ProfileAudits
            .Where(a => a.ServerId == server.Id && a.Status == ProfileChangeStatus.RollbackUnconfirmed)
            .OrderByDescending(a => a.StartedUtc)
            .FirstOrDefaultAsync(ct);
        if (unconfirmed is not null)
        {
            var oem = DellProfiles.All.First(p => p.IsRestoreOemAction);
            var rollback = server.PreferredTransport == TransportMode.Simulator
                ? await transport.ApplyProfileAsync(server, credentials, oem, ct)
                : await dellAdapter.ApplyViaRedfishAsync(server, credentials, oem, ct);
            if (rollback.Success)
            {
                unconfirmed.Status = ProfileChangeStatus.RolledBack;
                unconfirmed.RollbackConfirmed = true;
                unconfirmed.Message = "OEM automatic control restored after connectivity returned.";
                unconfirmed.VerifiedProfileId = rollback.ReadbackProfileId;
                unconfirmed.VerifiedProfileLabel = rollback.ReadbackProfileLabel;
                unconfirmed.CompletedUtc = DateTimeOffset.UtcNow;
                server.ActiveProfileId = rollback.ReadbackProfileId ?? oem.Id;
                server.ActiveProfileLabel = rollback.ReadbackProfileLabel ?? oem.Label;
            }
        }

        server.UpdatedUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        // Trim history older than 24h
        var cutoff = DateTimeOffset.UtcNow.AddHours(-24);
        await db.SensorHistory.Where(h => h.ServerId == server.Id && h.ObservedUtc < cutoff).ExecuteDeleteAsync(ct);
    }

    private static async Task UpsertCapability(AppDbContext db, Guid serverId, string name, bool supported, CapabilitySource source, string detail)
    {
        var existing = await db.Capabilities.FirstOrDefaultAsync(c => c.ServerId == serverId && c.Name == name);
        if (existing is null)
        {
            db.Capabilities.Add(new CapabilityRecord
            {
                ServerId = serverId,
                Name = name,
                Supported = supported,
                Source = source,
                Detail = detail
            });
        }
        else
        {
            existing.Supported = supported;
            existing.Source = source;
            existing.Detail = detail;
            existing.DeterminedUtc = DateTimeOffset.UtcNow;
        }
    }
}
