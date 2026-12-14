namespace IpmiFanControl.Core.Models;

public sealed class ManagedServer
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string BmcHost { get; set; } = string.Empty;
    public string? CredentialKey { get; set; }
    public string? Vendor { get; set; }
    public string? Model { get; set; }
    public string? BmcType { get; set; }
    public string? FirmwareVersion { get; set; }
    public string? ServiceTag { get; set; }
    public ConnectionState ConnectionState { get; set; } = ConnectionState.Unknown;
    public WriteCapability WriteCapability { get; set; } = WriteCapability.ReadOnly;
    public string? ActiveProfileId { get; set; }
    public string? ActiveProfileLabel { get; set; }
    public DateTimeOffset? LastSuccessfulPollUtc { get; set; }
    public DateTimeOffset? LastErrorUtc { get; set; }
    public string? LastError { get; set; }
    public bool LimitsVerified { get; set; }
    public bool SensorMappingsVerified { get; set; }
    public double? InletWarnC { get; set; } = 32;
    public double? InletCritC { get; set; } = 38;
    public double? CpuWarnC { get; set; } = 75;
    public double? CpuCritC { get; set; } = 90;
    public int StaleAfterSeconds { get; set; } = 120;
    public int VerificationWindowSeconds { get; set; } = 60;
    public TransportMode PreferredTransport { get; set; } = TransportMode.Simulator;
    public bool UseRedfishForProfiles { get; set; } = true;
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;

    public List<CapabilityRecord> Capabilities { get; set; } = [];
    public List<SensorSnapshot> LatestSensors { get; set; } = [];
}

public sealed class CapabilityRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ServerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool Supported { get; set; }
    public CapabilitySource Source { get; set; }
    public string? Detail { get; set; }
    public DateTimeOffset DeterminedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SensorSnapshot
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ServerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public SensorKind Kind { get; set; }
    public double? Value { get; set; }
    public string? Unit { get; set; }
    public SensorHealth Health { get; set; } = SensorHealth.Unknown;
    public string? RawStatus { get; set; }
    public DateTimeOffset ObservedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SensorHistoryPoint
{
    public long Id { get; set; }
    public Guid ServerId { get; set; }
    public string SensorName { get; set; } = string.Empty;
    public SensorKind Kind { get; set; }
    public double? Value { get; set; }
    public string? Unit { get; set; }
    public DateTimeOffset ObservedUtc { get; set; }
}

public sealed class CoolingProfileDefinition
{
    public string Id { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string VendorValue { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsOemAutomatic { get; set; }
    public bool IsRestoreOemAction { get; set; }
}

public sealed class ProfileChangeAudit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ServerId { get; set; }
    public string RequestedProfileId { get; set; } = string.Empty;
    public string RequestedProfileLabel { get; set; } = string.Empty;
    public string? PreviousProfileId { get; set; }
    public string? PreviousProfileLabel { get; set; }
    public string? VerifiedProfileId { get; set; }
    public string? VerifiedProfileLabel { get; set; }
    public ProfileChangeStatus Status { get; set; } = ProfileChangeStatus.Pending;
    public string? Message { get; set; }
    public bool RollbackAttempted { get; set; }
    public bool RollbackConfirmed { get; set; }
    public DateTimeOffset StartedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedUtc { get; set; }
}

public sealed class AppSettingsEntity
{
    public int Id { get; set; } = 1;
    public string? IpmitoolPath { get; set; }
    public int DefaultTimeoutSeconds { get; set; } = 20;
    public int PollIntervalSeconds { get; set; } = 30;
    public TransportMode DefaultTransport { get; set; } = TransportMode.Simulator;
    public bool SeedSimulatorServers { get; set; } = true;
}
