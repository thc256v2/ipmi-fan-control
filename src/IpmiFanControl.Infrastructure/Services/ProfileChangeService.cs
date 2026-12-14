using IpmiFanControl.Core.Abstractions;
using IpmiFanControl.Core.Models;
using IpmiFanControl.Core.Services;
using IpmiFanControl.Infrastructure.Data;
using IpmiFanControl.Infrastructure.Dell;
using IpmiFanControl.Infrastructure.Ipmi;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IpmiFanControl.Infrastructure.Services;

public sealed class ProfileChangeService(
    IServiceScopeFactory scopeFactory,
    ICredentialStore credentialStore,
    ITransportFactory transportFactory,
    DellIdracRedfishAdapter dellAdapter,
    ServerLockManager locks,
    ILogger<ProfileChangeService> logger)
{
    public async Task<ProfileChangeAudit> ApplyAsync(Guid serverId, string profileId, CancellationToken ct = default)
    {
        await using var lease = (IAsyncDisposable)EmptyAsync.Instance;
        using var serverLock = await locks.AcquireAsync(serverId, ct);

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var server = await db.Servers.FirstOrDefaultAsync(s => s.Id == serverId, ct)
                     ?? throw new InvalidOperationException("Server not found");

        var profile = DellProfiles.Find(profileId)
                      ?? throw new InvalidOperationException("Unknown cooling profile");

        var audit = new ProfileChangeAudit
        {
            ServerId = serverId,
            RequestedProfileId = profile.Id,
            RequestedProfileLabel = profile.Label,
            PreviousProfileId = server.ActiveProfileId,
            PreviousProfileLabel = server.ActiveProfileLabel,
            Status = ProfileChangeStatus.Pending
        };
        db.ProfileAudits.Add(audit);
        await db.SaveChangesAsync(ct);

        if (!server.LimitsVerified || !server.SensorMappingsVerified)
        {
            audit.Status = ProfileChangeStatus.Refused;
            audit.Message = "Refuse: temperature limits and required sensor mappings must be verified first.";
            audit.CompletedUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return audit;
        }

        if (server.WriteCapability != WriteCapability.VerifiedWrite && server.PreferredTransport != TransportMode.Simulator)
        {
            audit.Status = ProfileChangeStatus.Refused;
            audit.Message = "Refuse: write support not verified for this exact model/firmware.";
            audit.CompletedUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return audit;
        }

        if (string.IsNullOrWhiteSpace(server.CredentialKey))
        {
            audit.Status = ProfileChangeStatus.Failed;
            audit.Message = "No credentials stored for server.";
            audit.CompletedUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return audit;
        }

        var credentials = await credentialStore.GetAsync(server.CredentialKey, ct);
        if (credentials is null)
        {
            audit.Status = ProfileChangeStatus.Failed;
            audit.Message = "Credentials missing from secure store.";
            audit.CompletedUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return audit;
        }

        var sensors = await db.SensorSnapshots.Where(s => s.ServerId == serverId).ToListAsync(ct);
        if (!SensorsHealthyForChange(server, sensors, out var sensorReason))
        {
            audit.Status = ProfileChangeStatus.Refused;
            audit.Message = sensorReason;
            audit.CompletedUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return audit;
        }

        audit.Status = ProfileChangeStatus.Applying;
        await db.SaveChangesAsync(ct);

        ProfileApplyResult apply;
        if (server.PreferredTransport == TransportMode.Simulator)
        {
            var transport = transportFactory.Get(TransportMode.Simulator);
            apply = await transport.ApplyProfileAsync(server, credentials, profile, ct);
        }
        else if (server.UseRedfishForProfiles)
        {
            apply = await dellAdapter.ApplyViaRedfishAsync(server, credentials, profile, ct);
        }
        else
        {
            apply = new ProfileApplyResult { Success = false, Error = "No verified profile write transport available." };
        }

        if (!apply.Success)
        {
            audit.Status = ProfileChangeStatus.Failed;
            audit.Message = apply.Error ?? "Apply failed";
            audit.CompletedUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return audit;
        }

        audit.VerifiedProfileId = apply.ReadbackProfileId;
        audit.VerifiedProfileLabel = apply.ReadbackProfileLabel;
        audit.Status = ProfileChangeStatus.Verifying;
        server.ActiveProfileId = apply.ReadbackProfileId ?? profile.Id;
        server.ActiveProfileLabel = apply.ReadbackProfileLabel ?? profile.Label;
        server.UpdatedUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        var ok = await VerifyWindowAsync(server, credentials, db, ct);
        if (ok)
        {
            audit.Status = ProfileChangeStatus.Succeeded;
            audit.Message = "Readback and verification window passed.";
            audit.CompletedUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return audit;
        }

        // Rollback to OEM automatic
        audit.RollbackAttempted = true;
        var oem = DellProfiles.All.First(p => p.IsRestoreOemAction);
        ProfileApplyResult rollback;
        try
        {
            if (server.PreferredTransport == TransportMode.Simulator)
            {
                rollback = await transportFactory.Get(TransportMode.Simulator)
                    .ApplyProfileAsync(server, credentials, oem, ct);
            }
            else
            {
                rollback = await dellAdapter.ApplyViaRedfishAsync(server, credentials, oem, ct);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Rollback failed for {Server}", server.Name);
            rollback = new ProfileApplyResult { Success = false, Error = ex.Message };
        }

        if (rollback.Success)
        {
            audit.Status = ProfileChangeStatus.RolledBack;
            audit.RollbackConfirmed = true;
            audit.VerifiedProfileId = rollback.ReadbackProfileId;
            audit.VerifiedProfileLabel = rollback.ReadbackProfileLabel;
            audit.Message = "Verification failed; restored OEM automatic control.";
            server.ActiveProfileId = rollback.ReadbackProfileId ?? oem.Id;
            server.ActiveProfileLabel = rollback.ReadbackProfileLabel ?? oem.Label;
        }
        else
        {
            audit.Status = ProfileChangeStatus.RollbackUnconfirmed;
            audit.RollbackConfirmed = false;
            audit.Message = $"Verification failed; rollback unconfirmed: {rollback.Error}";
            server.ConnectionState = ConnectionState.Error;
            server.LastError = audit.Message;
        }

        audit.CompletedUtc = DateTimeOffset.UtcNow;
        server.UpdatedUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return audit;
    }

    public async Task ReconcileInterruptedAsync(CancellationToken ct = default)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var open = await db.ProfileAudits
            .Where(a => a.Status == ProfileChangeStatus.Pending
                        || a.Status == ProfileChangeStatus.Applying
                        || a.Status == ProfileChangeStatus.Verifying
                        || a.Status == ProfileChangeStatus.Interrupted
                        || a.Status == ProfileChangeStatus.RollbackUnconfirmed)
            .OrderBy(a => a.StartedUtc)
            .ToListAsync(ct);

        foreach (var audit in open)
        {
            var server = await db.Servers.FirstOrDefaultAsync(s => s.Id == audit.ServerId, ct);
            if (server is null || string.IsNullOrWhiteSpace(server.CredentialKey))
            {
                audit.Status = ProfileChangeStatus.Failed;
                audit.Message = "Interrupted change could not be reconciled (server/credentials missing).";
                audit.CompletedUtc = DateTimeOffset.UtcNow;
                continue;
            }

            var credentials = await credentialStore.GetAsync(server.CredentialKey, ct);
            if (credentials is null)
            {
                continue;
            }

            using var serverLock = await locks.AcquireAsync(server.Id, ct);
            var oem = DellProfiles.All.First(p => p.IsRestoreOemAction);
            audit.RollbackAttempted = true;

            ProfileApplyResult rollback;
            try
            {
                rollback = server.PreferredTransport == TransportMode.Simulator
                    ? await transportFactory.Get(TransportMode.Simulator).ApplyProfileAsync(server, credentials, oem, ct)
                    : await dellAdapter.ApplyViaRedfishAsync(server, credentials, oem, ct);
            }
            catch (Exception ex)
            {
                rollback = new ProfileApplyResult { Success = false, Error = ex.Message };
            }

            if (rollback.Success)
            {
                audit.Status = ProfileChangeStatus.RolledBack;
                audit.RollbackConfirmed = true;
                audit.Message = "Startup recovery restored OEM automatic control.";
                audit.VerifiedProfileId = rollback.ReadbackProfileId;
                audit.VerifiedProfileLabel = rollback.ReadbackProfileLabel;
                server.ActiveProfileId = rollback.ReadbackProfileId ?? oem.Id;
                server.ActiveProfileLabel = rollback.ReadbackProfileLabel ?? oem.Label;
                server.LastError = null;
            }
            else
            {
                audit.Status = ProfileChangeStatus.RollbackUnconfirmed;
                audit.RollbackConfirmed = false;
                audit.Message = $"Startup recovery could not confirm OEM restore: {rollback.Error}";
                server.LastError = audit.Message;
            }

            audit.CompletedUtc = DateTimeOffset.UtcNow;
            server.UpdatedUtc = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task<bool> VerifyWindowAsync(ManagedServer server, BmcCredentials credentials, AppDbContext db, CancellationToken ct)
    {
        var transport = transportFactory.Get(server.PreferredTransport);
        var deadline = DateTimeOffset.UtcNow.AddSeconds(Math.Max(5, server.VerificationWindowSeconds));
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var poll = await transport.PollAsync(server, credentials, ct);
            if (!poll.Success || !poll.Connected)
            {
                return false;
            }

            if (!SensorsHealthyForChange(server, poll.Sensors, out _))
            {
                return false;
            }

            // Persist a couple of history points during verification
            foreach (var s in poll.Sensors.Where(x => x.Kind is SensorKind.Cpu or SensorKind.Inlet or SensorKind.FanRpm))
            {
                db.SensorHistory.Add(new SensorHistoryPoint
                {
                    ServerId = server.Id,
                    SensorName = s.Name,
                    Kind = s.Kind,
                    Value = s.Value,
                    Unit = s.Unit,
                    ObservedUtc = s.ObservedUtc
                });
            }

            await db.SaveChangesAsync(ct);
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }

        return true;
    }

    public static bool SensorsHealthyForChange(ManagedServer server, IEnumerable<SensorSnapshot> sensors, out string reason)
    {
        var list = sensors.ToList();
        var required = list.Where(s => s.Kind is SensorKind.Inlet or SensorKind.Cpu).ToList();
        if (required.Count == 0)
        {
            reason = "Refuse: required inlet/CPU sensors not present.";
            return false;
        }

        if (required.Any(s => s.Health is SensorHealth.Fault or SensorHealth.Unavailable or SensorHealth.Critical))
        {
            reason = "Refuse: required sensors are unhealthy.";
            return false;
        }

        foreach (var s in required.Where(x => x.Value is not null))
        {
            if (s.Kind == SensorKind.Inlet && server.InletCritC is not null && s.Value >= server.InletCritC)
            {
                reason = $"Refuse: inlet {s.Value:0.#}°C at/above critical limit.";
                return false;
            }

            if (s.Kind == SensorKind.Cpu && server.CpuCritC is not null && s.Value >= server.CpuCritC)
            {
                reason = $"Refuse: {s.Name} {s.Value:0.#}°C at/above critical limit.";
                return false;
            }
        }

        if (IpmiFanControl.Core.Parsing.IpmiSensorParser.IsStale(server.LastSuccessfulPollUtc, server.StaleAfterSeconds)
            && server.PreferredTransport != TransportMode.Simulator)
        {
            reason = "Refuse: sensor data is stale.";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    private sealed class EmptyAsync : IAsyncDisposable
    {
        public static readonly EmptyAsync Instance = new();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
