using IpmiFanControl.Core.Models;

namespace IpmiFanControl.Core.Dtos;

public sealed record SetupStatusDto(
    bool IpmitoolFound,
    string? IpmitoolPath,
    string? IpmitoolVersion,
    string DefaultTransport,
    string BindAddress,
    int Port,
    string DatabasePath,
    int ServerCount);

public sealed record AddServerRequest(
    string Name,
    string BmcHost,
    string Username,
    string Password,
    TransportMode? Transport,
    bool UseRedfishForProfiles = true);

public sealed record UpdateLimitsRequest(
    double? InletWarnC,
    double? InletCritC,
    double? CpuWarnC,
    double? CpuCritC,
    int? StaleAfterSeconds,
    int? VerificationWindowSeconds,
    bool LimitsVerified,
    bool SensorMappingsVerified);

public sealed record SetupIpmitoolRequest(string? IpmitoolPath);

public sealed record ApplyProfileRequest(string ProfileId);

public sealed record SensorDto(
    string Name,
    SensorKind Kind,
    double? Value,
    string? Unit,
    SensorHealth Health,
    string? RawStatus,
    DateTimeOffset ObservedUtc);

public sealed record CapabilityDto(
    string Name,
    bool Supported,
    CapabilitySource Source,
    string? Detail,
    DateTimeOffset DeterminedUtc);

public sealed record ProfileDto(
    string Id,
    string Label,
    string? Description,
    bool IsOemAutomatic,
    bool IsRestoreOemAction);

public sealed record WarningDto(string Code, string Message, string Severity);

public sealed record FleetServerDto(
    Guid Id,
    string Name,
    string? Model,
    string? Vendor,
    string? BmcType,
    string? FirmwareVersion,
    ConnectionState ConnectionState,
    WriteCapability WriteCapability,
    string? ActiveProfileLabel,
    string? HottestSensorLabel,
    double? HottestSensorC,
    double? InletC,
    int? HighestFanRpm,
    DateTimeOffset? LastSuccessfulPollUtc,
    bool IsStale,
    IReadOnlyList<WarningDto> Warnings);

public sealed record ServerDetailDto(
    Guid Id,
    string Name,
    string BmcHost,
    string? Vendor,
    string? Model,
    string? BmcType,
    string? FirmwareVersion,
    string? ServiceTag,
    ConnectionState ConnectionState,
    WriteCapability WriteCapability,
    string? ActiveProfileId,
    string? ActiveProfileLabel,
    DateTimeOffset? LastSuccessfulPollUtc,
    bool IsStale,
    string? LastError,
    bool LimitsVerified,
    bool SensorMappingsVerified,
    double? InletWarnC,
    double? InletCritC,
    double? CpuWarnC,
    double? CpuCritC,
    int StaleAfterSeconds,
    int VerificationWindowSeconds,
    TransportMode PreferredTransport,
    bool UseRedfishForProfiles,
    IReadOnlyList<SensorDto> Sensors,
    IReadOnlyList<CapabilityDto> Capabilities,
    IReadOnlyList<ProfileDto> AvailableProfiles,
    IReadOnlyList<WarningDto> Warnings);

public sealed record HistoryPointDto(
    DateTimeOffset ObservedUtc,
    string SensorName,
    SensorKind Kind,
    double? Value,
    string? Unit);

public sealed record AuditDto(
    Guid Id,
    string RequestedProfileLabel,
    string? PreviousProfileLabel,
    string? VerifiedProfileLabel,
    ProfileChangeStatus Status,
    string? Message,
    bool RollbackAttempted,
    bool RollbackConfirmed,
    DateTimeOffset StartedUtc,
    DateTimeOffset? CompletedUtc);

public sealed record HistoryResponseDto(
    IReadOnlyList<HistoryPointDto> Points,
    IReadOnlyList<AuditDto> ProfileChanges);
