using IpmiFanControl.Core.Models;
using IpmiFanControl.Core.Parsing;
using IpmiFanControl.Core.Services;

namespace IpmiFanControl.Tests;

public class StaleDataTests
{
    [Fact]
    public void IsStale_WhenNeverPolled()
    {
        Assert.True(IpmiSensorParser.IsStale(null, 120));
    }

    [Fact]
    public void IsStale_WhenOutsideWindow()
    {
        var now = DateTimeOffset.Parse("2026-01-01T12:00:00Z");
        var last = now.AddSeconds(-121);
        Assert.True(IpmiSensorParser.IsStale(last, 120, now));
        Assert.False(IpmiSensorParser.IsStale(last.AddSeconds(2), 120, now));
    }

    [Fact]
    public void FleetMapper_MarksStaleConnectionAndWarning()
    {
        var server = new ManagedServer
        {
            Name = "host",
            BmcHost = "10.0.0.1",
            ConnectionState = ConnectionState.Connected,
            LastSuccessfulPollUtc = DateTimeOffset.UtcNow.AddMinutes(-10),
            StaleAfterSeconds = 60,
            LatestSensors =
            [
                new SensorSnapshot { Name = "Inlet Temp", Kind = SensorKind.Inlet, Value = 24, Unit = "C" },
                new SensorSnapshot { Name = "Fan1A", Kind = SensorKind.FanRpm, Value = 4000, Unit = "RPM" }
            ]
        };

        var dto = FleetMapper.ToFleetDto(server);
        Assert.True(dto.IsStale);
        Assert.Equal(ConnectionState.Stale, dto.ConnectionState);
        Assert.Contains(dto.Warnings, w => w.Code == "stale_data");
        Assert.Equal(4000, dto.HighestFanRpm);
    }
}
