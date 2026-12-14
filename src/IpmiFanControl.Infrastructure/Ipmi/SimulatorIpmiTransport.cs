using IpmiFanControl.Core.Abstractions;
using IpmiFanControl.Core.Models;

namespace IpmiFanControl.Infrastructure.Ipmi;

public enum SimulatorScenario
{
    Normal,
    RisingTemps,
    StaleData,
    Disconnected,
    FailedWrite
}

public sealed class SimulatorIpmiTransport : IIpmiTransport
{
    private readonly Dictionary<Guid, SimState> _states = new();
    private readonly object _gate = new();

    public TransportMode Mode => TransportMode.Simulator;

    public Task<bool> VerifyExecutableAsync(CancellationToken ct = default) => Task.FromResult(true);

    public Task<DiscoveryResult> DiscoverAsync(ManagedServer server, BmcCredentials credentials, CancellationToken ct = default)
    {
        var state = GetOrCreate(server);
        if (state.Scenario == SimulatorScenario.Disconnected)
        {
            return Task.FromResult(new DiscoveryResult
            {
                Success = false,
                Error = "Simulated BMC disconnected"
            });
        }

        state.Tick++;
        var sensors = BuildSensors(server.Id, state);
        return Task.FromResult(new DiscoveryResult
        {
            Success = true,
            Vendor = "Dell",
            Model = state.Model,
            BmcType = "iDRAC9",
            FirmwareVersion = state.Firmware,
            ServiceTag = state.ServiceTag,
            Sensors = sensors,
            ActiveProfileId = state.ProfileId,
            ActiveProfileLabel = state.ProfileLabel,
            AvailableProfiles = DellProfiles.All,
            Capabilities =
            [
                Cap(server.Id, "sensor_read", true, CapabilitySource.Simulator, "Simulator sensor list"),
                Cap(server.Id, "fan_rpm_read", true, CapabilitySource.Simulator, "Simulator fan RPM"),
                Cap(server.Id, "thermal_profile_read", true, CapabilitySource.Simulator, "Simulator thermal profile"),
                Cap(server.Id, "thermal_profile_write", state.WriteEnabled, CapabilitySource.Simulator,
                    state.WriteEnabled
                        ? "Exact model/firmware matched in simulator write allow-list"
                        : "Unknown/unverified model stays read-only")
            ]
        });
    }

    public Task<PollResult> PollAsync(ManagedServer server, BmcCredentials credentials, CancellationToken ct = default)
    {
        var state = GetOrCreate(server);
        if (state.Scenario == SimulatorScenario.Disconnected)
        {
            return Task.FromResult(new PollResult
            {
                Success = false,
                Connected = false,
                Error = "Simulated BMC disconnected"
            });
        }

        if (state.Scenario != SimulatorScenario.StaleData)
        {
            state.Tick++;
        }

        return Task.FromResult(new PollResult
        {
            Success = true,
            Connected = true,
            Sensors = BuildSensors(server.Id, state),
            ActiveProfileId = state.ProfileId,
            ActiveProfileLabel = state.ProfileLabel
        });
    }

    public Task<IReadOnlyList<CoolingProfileDefinition>> GetProfilesAsync(ManagedServer server, BmcCredentials credentials, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<CoolingProfileDefinition>>(DellProfiles.All);

    public Task<ProfileApplyResult> ApplyProfileAsync(ManagedServer server, BmcCredentials credentials, CoolingProfileDefinition profile, CancellationToken ct = default)
    {
        var state = GetOrCreate(server);
        if (state.Scenario == SimulatorScenario.Disconnected)
        {
            return Task.FromResult(new ProfileApplyResult { Success = false, Error = "Simulated BMC disconnected" });
        }

        if (!state.WriteEnabled || state.Scenario == SimulatorScenario.FailedWrite)
        {
            return Task.FromResult(new ProfileApplyResult
            {
                Success = false,
                Error = state.Scenario == SimulatorScenario.FailedWrite
                    ? "Simulated write failure"
                    : "Write not enabled for this simulated server"
            });
        }

        state.ProfileId = profile.Id;
        state.ProfileLabel = profile.Label;
        return Task.FromResult(new ProfileApplyResult
        {
            Success = true,
            ReadbackProfileId = profile.Id,
            ReadbackProfileLabel = profile.Label
        });
    }

    public Task<string?> ReadActiveProfileAsync(ManagedServer server, BmcCredentials credentials, CancellationToken ct = default)
    {
        var state = GetOrCreate(server);
        return Task.FromResult<string?>(state.ProfileId);
    }

    public void ConfigureScenario(Guid serverId, SimulatorScenario scenario)
    {
        lock (_gate)
        {
            var state = _states.GetValueOrDefault(serverId) ?? new SimState();
            state.Scenario = scenario;
            _states[serverId] = state;
        }
    }

    public void ForceProfile(Guid serverId, string profileId, string label)
    {
        lock (_gate)
        {
            var state = GetOrCreateUnlocked(serverId);
            state.ProfileId = profileId;
            state.ProfileLabel = label;
        }
    }

    private SimState GetOrCreate(ManagedServer server)
    {
        lock (_gate)
        {
            if (_states.TryGetValue(server.Id, out var existing))
            {
                return existing;
            }

            var scenario = GuessScenario(server.Name);
            var writeEnabled = server.Name.Contains("write", StringComparison.OrdinalIgnoreCase)
                               || server.Name.Contains("r750", StringComparison.OrdinalIgnoreCase)
                               || scenario is SimulatorScenario.FailedWrite or SimulatorScenario.RisingTemps or SimulatorScenario.Normal
                                  && server.Name.Contains("verified", StringComparison.OrdinalIgnoreCase);

            // Default seed: verified Dell R750 gets write; others read-only unless named for write tests
            if (server.Name.Contains("r750", StringComparison.OrdinalIgnoreCase) ||
                server.Name.Contains("verified", StringComparison.OrdinalIgnoreCase))
            {
                writeEnabled = true;
            }

            if (server.Name.Contains("readonly", StringComparison.OrdinalIgnoreCase) ||
                server.Name.Contains("unknown", StringComparison.OrdinalIgnoreCase))
            {
                writeEnabled = false;
            }

            var state = new SimState
            {
                Scenario = scenario,
                WriteEnabled = writeEnabled,
                Model = writeEnabled ? "PowerEdge R750" : GuessModel(server.Name),
                Firmware = writeEnabled ? "7.00.00.00" : "2.10.10.10",
                ServiceTag = $"SIM{Math.Abs(server.Id.GetHashCode()) % 100000:D5}"
            };
            _states[server.Id] = state;
            return state;
        }
    }

    private SimState GetOrCreateUnlocked(Guid serverId)
    {
        if (_states.TryGetValue(serverId, out var existing))
        {
            return existing;
        }

        var state = new SimState();
        _states[serverId] = state;
        return state;
    }

    private static SimulatorScenario GuessScenario(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("rising")) return SimulatorScenario.RisingTemps;
        if (n.Contains("stale")) return SimulatorScenario.StaleData;
        if (n.Contains("disconnect")) return SimulatorScenario.Disconnected;
        if (n.Contains("failwrite") || n.Contains("failed-write")) return SimulatorScenario.FailedWrite;
        return SimulatorScenario.Normal;
    }

    private static string GuessModel(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("r740")) return "PowerEdge R740";
        if (n.Contains("r640")) return "PowerEdge R640";
        if (n.Contains("unknown")) return "PowerEdge Unknown";
        return "PowerEdge R650";
    }

    private static IReadOnlyList<SensorSnapshot> BuildSensors(Guid serverId, SimState state)
    {
        var rising = state.Scenario == SimulatorScenario.RisingTemps ? state.Tick * 0.8 : 0;
        var now = DateTimeOffset.UtcNow;
        return
        [
            Sen(serverId, "Inlet Temp", SensorKind.Inlet, 22 + rising * 0.3, "C", SensorHealth.Ok, now),
            Sen(serverId, "Exhaust Temp", SensorKind.Exhaust, 35 + rising * 0.4, "C", SensorHealth.Ok, now),
            Sen(serverId, "Temp_CPU1", SensorKind.Cpu, 48 + rising, "C", rising > 35 ? SensorHealth.Warning : SensorHealth.Ok, now),
            Sen(serverId, "Temp_CPU2", SensorKind.Cpu, 46 + rising * 0.9, "C", SensorHealth.Ok, now),
            Sen(serverId, "Fan1A", SensorKind.FanRpm, 3200 + rising * 80, "RPM", SensorHealth.Ok, now),
            Sen(serverId, "Fan2A", SensorKind.FanRpm, 3180 + rising * 75, "RPM", SensorHealth.Ok, now),
            Sen(serverId, "Fan3A", SensorKind.FanRpm, 3250 + rising * 90, "RPM", SensorHealth.Ok, now)
        ];
    }

    private static SensorSnapshot Sen(Guid serverId, string name, SensorKind kind, double value, string unit, SensorHealth health, DateTimeOffset now) =>
        new()
        {
            ServerId = serverId,
            Name = name,
            Kind = kind,
            Value = Math.Round(value, 1),
            Unit = unit,
            Health = health,
            RawStatus = health == SensorHealth.Ok ? "ok" : "nc",
            ObservedUtc = now
        };

    private static CapabilityRecord Cap(Guid serverId, string name, bool supported, CapabilitySource source, string detail) =>
        new()
        {
            ServerId = serverId,
            Name = name,
            Supported = supported,
            Source = source,
            Detail = detail
        };

    private sealed class SimState
    {
        public SimulatorScenario Scenario { get; set; } = SimulatorScenario.Normal;
        public bool WriteEnabled { get; set; }
        public string Model { get; set; } = "PowerEdge R750";
        public string Firmware { get; set; } = "7.00.00.00";
        public string ServiceTag { get; set; } = "SIM00000";
        public string ProfileId { get; set; } = "dell-default";
        public string ProfileLabel { get; set; } = "Default Thermal Profile Settings";
        public int Tick { get; set; }
    }
}

public static class DellProfiles
{
    public static IReadOnlyList<CoolingProfileDefinition> All { get; } =
    [
        new()
        {
            Id = "dell-default",
            Label = "Default Thermal Profile Settings",
            VendorValue = "Default Thermal Profile Settings",
            Description = "Follows System BIOS System Profile thermal settings (Dell OEM automatic baseline).",
            IsOemAutomatic = true,
            IsRestoreOemAction = true
        },
        new()
        {
            Id = "dell-min-power",
            Label = "Minimum Power",
            VendorValue = "Minimum Power",
            Description = "Dell documented quieter/lower-fan thermal profile (often used for acoustic-sensitive environments)."
        },
        new()
        {
            Id = "dell-max-perf",
            Label = "Maximum Performance",
            VendorValue = "Maximum Performance",
            Description = "Dell documented higher-cooling profile to reduce throttling risk."
        },
        new()
        {
            Id = "dell-sound-cap",
            Label = "Sound Cap",
            VendorValue = "Sound Cap",
            Description = "Dell documented acoustic cap; may reduce performance. Not available on all models."
        }
    ];

    public static CoolingProfileDefinition? Find(string idOrValue) =>
        All.FirstOrDefault(p =>
            p.Id.Equals(idOrValue, StringComparison.OrdinalIgnoreCase) ||
            p.VendorValue.Equals(idOrValue, StringComparison.OrdinalIgnoreCase) ||
            p.Label.Equals(idOrValue, StringComparison.OrdinalIgnoreCase));
}
