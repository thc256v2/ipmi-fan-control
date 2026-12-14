using System.Globalization;
using System.Text.RegularExpressions;
using IpmiFanControl.Core.Models;

namespace IpmiFanControl.Core.Parsing;

public static partial class IpmiSensorParser
{
    // ipmitool sensor / sdr elist style:
    // Temp_Inlet       | 23.000     | degrees C  | ok    | na        | na        | na        | 42.000    | 47.000    | na
    // Fan1A            | 3360.000   | RPM        | ok    | na        | na        | na        | na        | na        | na
    [GeneratedRegex(
        @"^(?<name>[^|]+)\|(?<value>[^|]+)\|(?<unit>[^|]+)\|(?<status>[^|]*)",
        RegexOptions.Compiled)]
    private static partial Regex SensorLineRegex();

    public static IReadOnlyList<SensorSnapshot> ParseSensorList(string output, Guid serverId, DateTimeOffset? observedUtc = null)
    {
        var observed = observedUtc ?? DateTimeOffset.UtcNow;
        var results = new List<SensorSnapshot>();

        foreach (var rawLine in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("Unable", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var match = SensorLineRegex().Match(line);
            if (!match.Success)
            {
                continue;
            }

            var name = match.Groups["name"].Value.Trim();
            var valueText = match.Groups["value"].Value.Trim();
            var unit = match.Groups["unit"].Value.Trim();
            var status = match.Groups["status"].Value.Trim();

            double? value = null;
            if (!IsNa(valueText) &&
                double.TryParse(valueText, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            {
                value = parsed;
            }

            var kind = ClassifySensor(name, unit);
            var health = ClassifyHealth(status, value is null && !IsNa(valueText));

            results.Add(new SensorSnapshot
            {
                ServerId = serverId,
                Name = name,
                Kind = kind,
                Value = value,
                Unit = NormalizeUnit(unit),
                Health = health,
                RawStatus = string.IsNullOrWhiteSpace(status) ? null : status,
                ObservedUtc = observed
            });
        }

        return results;
    }

    public static SensorKind ClassifySensor(string name, string? unit = null)
    {
        var n = name.ToLowerInvariant();
        var u = (unit ?? string.Empty).ToLowerInvariant();

        if (u.Contains("rpm", StringComparison.Ordinal) || n.Contains("fan", StringComparison.Ordinal))
        {
            return SensorKind.FanRpm;
        }

        if (n.Contains("inlet", StringComparison.Ordinal) || n.Contains("intake", StringComparison.Ordinal) ||
            n.Contains("ambient", StringComparison.Ordinal) || n.Contains("inlet temp", StringComparison.Ordinal))
        {
            return SensorKind.Inlet;
        }

        if (n.Contains("exhaust", StringComparison.Ordinal) || n.Contains("outlet", StringComparison.Ordinal))
        {
            return SensorKind.Exhaust;
        }

        if (n.Contains("cpu", StringComparison.Ordinal) || n.Contains("proc", StringComparison.Ordinal) ||
            n.Contains("temp_cpu", StringComparison.Ordinal))
        {
            return SensorKind.Cpu;
        }

        if (u.Contains("degrees", StringComparison.Ordinal) || u.Contains("c", StringComparison.Ordinal) ||
            n.Contains("temp", StringComparison.Ordinal))
        {
            return SensorKind.System;
        }

        return SensorKind.Other;
    }

    public static SensorHealth ClassifyHealth(string? status, bool valueMissing = false)
    {
        if (valueMissing)
        {
            return SensorHealth.Unavailable;
        }

        if (string.IsNullOrWhiteSpace(status))
        {
            return SensorHealth.Unknown;
        }

        var s = status.Trim().ToLowerInvariant();
        return s switch
        {
            "ok" or "nominal" => SensorHealth.Ok,
            "nc" or "non-critical" or "warning" => SensorHealth.Warning,
            "cr" or "critical" => SensorHealth.Critical,
            "nr" or "non-recoverable" or "fault" => SensorHealth.Fault,
            "ns" or "not readable" or "disabled" or "na" => SensorHealth.Unavailable,
            _ => SensorHealth.Unknown
        };
    }

    public static bool IsStale(DateTimeOffset? lastSuccessfulPollUtc, int staleAfterSeconds, DateTimeOffset? nowUtc = null)
    {
        if (lastSuccessfulPollUtc is null)
        {
            return true;
        }

        var now = nowUtc ?? DateTimeOffset.UtcNow;
        return (now - lastSuccessfulPollUtc.Value).TotalSeconds > staleAfterSeconds;
    }

    private static bool IsNa(string text) =>
        string.Equals(text, "na", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(text, "n/a", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(text, "disabled", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(text, "no reading", StringComparison.OrdinalIgnoreCase);

    private static string? NormalizeUnit(string unit)
    {
        if (string.IsNullOrWhiteSpace(unit) || IsNa(unit))
        {
            return null;
        }

        var u = unit.Trim();
        if (u.Contains("degrees", StringComparison.OrdinalIgnoreCase))
        {
            return "C";
        }

        if (u.Contains("rpm", StringComparison.OrdinalIgnoreCase))
        {
            return "RPM";
        }

        return u;
    }
}
