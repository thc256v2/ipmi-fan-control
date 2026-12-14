namespace IpmiFanControl.Core.Options;

public sealed class AppOptions
{
    public const string SectionName = "IpmiFanControl";

    public string BindAddress { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 5177;
    public string DatabasePath { get; set; } = "Data/ipmi-fan-control.db";
    public string? IpmitoolPath { get; set; }
    public int DefaultTimeoutSeconds { get; set; } = 20;
    public int PollIntervalSeconds { get; set; } = 30;
    public string DefaultTransport { get; set; } = "Simulator";
    public bool SeedSimulatorServers { get; set; } = true;
    public DellWriteAdapterOptions Dell { get; set; } = new();
}

public sealed class DellWriteAdapterOptions
{
    /// <summary>
    /// Exact model strings allowed for verified write support (case-insensitive).
    /// Unknown models stay read-only.
    /// </summary>
    public string[] AllowedModels { get; set; } =
    [
        "PowerEdge R740",
        "PowerEdge R750",
        "PowerEdge R650",
        "PowerEdge R640"
    ];

    /// <summary>
    /// Minimum iDRAC firmware for Redfish thermal profile writes (inclusive).
    /// Documented Dell guidance recommends iDRAC 3.30.30.30+.
    /// </summary>
    public string MinimumFirmware { get; set; } = "3.30.30.30";

    public bool RequireHttps { get; set; } = true;
    public bool AllowSelfSignedCertificates { get; set; } = true;
}
