using IpmiFanControl.Core.Models;
using IpmiFanControl.Core.Parsing;

namespace IpmiFanControl.Tests;

public class SensorParserTests
{
    private const string Sample = """
        Inlet Temp       | 23.000     | degrees C  | ok    | na        | na        | na        | 42.000    | 47.000    | na
        Exhaust Temp     | 36.000     | degrees C  | ok    | na        | na        | na        | na        | na        | na
        Temp_CPU1        | 52.000     | degrees C  | ok    | na        | na        | na        | na        | na        | na
        Fan1A            | 3360.000   | RPM        | ok    | na        | na        | na        | na        | na        | na
        Fan2A            | na         | RPM        | ns    | na        | na        | na        | na        | na        | na
        Unknown Thing    | 12.000     | volts      | nc    | na        | na        | na        | na        | na        | na
        """;

    [Fact]
    public void ParseSensorList_ClassifiesDellStyleSensors()
    {
        var serverId = Guid.NewGuid();
        var sensors = IpmiSensorParser.ParseSensorList(Sample, serverId);

        Assert.Contains(sensors, s => s.Name == "Inlet Temp" && s.Kind == SensorKind.Inlet && s.Value == 23);
        Assert.Contains(sensors, s => s.Name == "Temp_CPU1" && s.Kind == SensorKind.Cpu);
        Assert.Contains(sensors, s => s.Name == "Fan1A" && s.Kind == SensorKind.FanRpm && s.Value == 3360);
        Assert.Contains(sensors, s => s.Name == "Fan2A" && s.Health == SensorHealth.Unavailable && s.Value is null);
        Assert.Contains(sensors, s => s.Name == "Unknown Thing" && s.Health == SensorHealth.Warning);
    }

    [Theory]
    [InlineData("Inlet Temp", "degrees C", SensorKind.Inlet)]
    [InlineData("Temp_CPU1", "degrees C", SensorKind.Cpu)]
    [InlineData("Exhaust Temp", "C", SensorKind.Exhaust)]
    [InlineData("Fan3A", "RPM", SensorKind.FanRpm)]
    public void ClassifySensor_UsesNameAndUnit(string name, string unit, SensorKind expected)
    {
        Assert.Equal(expected, IpmiSensorParser.ClassifySensor(name, unit));
    }
}
