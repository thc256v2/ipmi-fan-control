using IpmiFanControl.Core.Models;

namespace IpmiFanControl.Core.Abstractions;

public sealed class BmcCredentials
{
    public string Username { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
}

public sealed class DiscoveryResult
{
    public bool Success { get; init; }
    public string? Vendor { get; init; }
    public string? Model { get; init; }
    public string? BmcType { get; init; }
    public string? FirmwareVersion { get; init; }
    public string? ServiceTag { get; init; }
    public string? Error { get; init; }
    public IReadOnlyList<CapabilityRecord> Capabilities { get; init; } = [];
    public IReadOnlyList<SensorSnapshot> Sensors { get; init; } = [];
    public string? ActiveProfileId { get; init; }
    public string? ActiveProfileLabel { get; init; }
    public IReadOnlyList<CoolingProfileDefinition> AvailableProfiles { get; init; } = [];
}

public sealed class PollResult
{
    public bool Success { get; init; }
    public bool Connected { get; init; }
    public string? Error { get; init; }
    public IReadOnlyList<SensorSnapshot> Sensors { get; init; } = [];
    public string? ActiveProfileId { get; init; }
    public string? ActiveProfileLabel { get; init; }
}

public sealed class ProfileApplyResult
{
    public bool Success { get; init; }
    public string? Error { get; init; }
    public string? ReadbackProfileId { get; init; }
    public string? ReadbackProfileLabel { get; init; }
}

public interface IIpmiTransport
{
    TransportMode Mode { get; }
    Task<bool> VerifyExecutableAsync(CancellationToken ct = default);
    Task<DiscoveryResult> DiscoverAsync(ManagedServer server, BmcCredentials credentials, CancellationToken ct = default);
    Task<PollResult> PollAsync(ManagedServer server, BmcCredentials credentials, CancellationToken ct = default);
    Task<IReadOnlyList<CoolingProfileDefinition>> GetProfilesAsync(ManagedServer server, BmcCredentials credentials, CancellationToken ct = default);
    Task<ProfileApplyResult> ApplyProfileAsync(ManagedServer server, BmcCredentials credentials, CoolingProfileDefinition profile, CancellationToken ct = default);
    Task<string?> ReadActiveProfileAsync(ManagedServer server, BmcCredentials credentials, CancellationToken ct = default);
}

public interface ITransportFactory
{
    IIpmiTransport Get(TransportMode mode);
}

public interface ICredentialStore
{
    Task SaveAsync(string key, BmcCredentials credentials, CancellationToken ct = default);
    Task<BmcCredentials?> GetAsync(string key, CancellationToken ct = default);
    Task DeleteAsync(string key, CancellationToken ct = default);
}

public interface IVendorWriteAdapter
{
    string VendorName { get; }
    bool TryMatch(ManagedServer server, out string reason);
    IReadOnlyList<CoolingProfileDefinition> GetDocumentedProfiles(ManagedServer server);
    Task<ProfileApplyResult> ApplyViaRedfishAsync(ManagedServer server, BmcCredentials credentials, CoolingProfileDefinition profile, CancellationToken ct = default);
    Task<(string? Id, string? Label)> ReadProfileViaRedfishAsync(ManagedServer server, BmcCredentials credentials, CancellationToken ct = default);
}
