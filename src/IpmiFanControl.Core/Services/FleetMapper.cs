using IpmiFanControl.Core.Dtos;
using IpmiFanControl.Core.Models;
using IpmiFanControl.Core.Parsing;

namespace IpmiFanControl.Core.Services;

public static class FleetMapper
{
    public static FleetServerDto ToFleetDto(ManagedServer server, DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var stale = IpmiSensorParser.IsStale(server.LastSuccessfulPollUtc, server.StaleAfterSeconds, now);
        var sensors = server.LatestSensors;
        var temps = sensors.Where(s => s.Value is not null && s.Kind is SensorKind.Cpu or SensorKind.Inlet or SensorKind.Exhaust or SensorKind.System).ToList();
        var hottest = temps.OrderByDescending(s => s.Value).FirstOrDefault();
        var inlet = sensors.FirstOrDefault(s => s.Kind == SensorKind.Inlet);
        var maxFan = sensors.Where(s => s.Kind == SensorKind.FanRpm && s.Value is not null)
            .Select(s => (int?)Math.Round(s.Value!.Value))
            .DefaultIfEmpty(null)
            .Max();

        return new FleetServerDto(
            server.Id,
            server.Name,
            server.Model,
            server.Vendor,
            server.BmcType,
            server.FirmwareVersion,
            stale && server.ConnectionState == ConnectionState.Connected ? ConnectionState.Stale : server.ConnectionState,
            server.WriteCapability,
            server.ActiveProfileLabel,
            hottest?.Name,
            hottest?.Value,
            inlet?.Value,
            maxFan,
            server.LastSuccessfulPollUtc,
            stale,
            BuildWarnings(server, stale, sensors));
    }

    public static IReadOnlyList<WarningDto> BuildWarnings(ManagedServer server, bool stale, IEnumerable<SensorSnapshot> sensors)
    {
        var warnings = new List<WarningDto>();

        if (server.ConnectionState == ConnectionState.Disconnected)
        {
            warnings.Add(new WarningDto("bmc_disconnected", "BMC unreachable", "error"));
        }

        if (stale)
        {
            warnings.Add(new WarningDto("stale_data", "Sensor data is stale", "warning"));
        }

        if (!string.IsNullOrWhiteSpace(server.LastError) && server.ConnectionState == ConnectionState.Error)
        {
            warnings.Add(new WarningDto("poll_error", "Last poll failed", "error"));
        }

        foreach (var fault in sensors.Where(s => s.Health is SensorHealth.Fault or SensorHealth.Critical))
        {
            warnings.Add(new WarningDto("sensor_fault", $"{fault.Name}: {fault.Health}", "error"));
        }

        foreach (var sensor in sensors.Where(s => s.Value is not null))
        {
            if (sensor.Kind == SensorKind.Inlet && server.InletCritC is not null && sensor.Value >= server.InletCritC)
            {
                warnings.Add(new WarningDto("inlet_crit", $"Inlet {sensor.Value:0.#}°C near/above critical", "error"));
            }
            else if (sensor.Kind == SensorKind.Inlet && server.InletWarnC is not null && sensor.Value >= server.InletWarnC)
            {
                warnings.Add(new WarningDto("inlet_warn", $"Inlet {sensor.Value:0.#}°C near warning limit", "warning"));
            }

            if (sensor.Kind == SensorKind.Cpu && server.CpuCritC is not null && sensor.Value >= server.CpuCritC)
            {
                warnings.Add(new WarningDto("cpu_crit", $"{sensor.Name} {sensor.Value:0.#}°C near/above critical", "error"));
            }
            else if (sensor.Kind == SensorKind.Cpu && server.CpuWarnC is not null && sensor.Value >= server.CpuWarnC)
            {
                warnings.Add(new WarningDto("cpu_warn", $"{sensor.Name} {sensor.Value:0.#}°C near warning limit", "warning"));
            }
        }

        if (server.WriteCapability == WriteCapability.ReadOnly)
        {
            warnings.Add(new WarningDto("read_only", "Write support not verified for this model/firmware", "info"));
        }

        return warnings;
    }
}
