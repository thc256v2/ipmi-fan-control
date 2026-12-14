namespace IpmiFanControl.Core.Models;

public enum ConnectionState
{
    Unknown = 0,
    Connected = 1,
    Disconnected = 2,
    Stale = 3,
    Error = 4
}

public enum WriteCapability
{
    ReadOnly = 0,
    VerifiedWrite = 1
}

public enum CapabilitySource
{
    Unknown = 0,
    IpmitoolProbe = 1,
    RedfishProbe = 2,
    VendorAdapterExactMatch = 3,
    Simulator = 4,
    ManualOverride = 5
}

public enum SensorKind
{
    Other = 0,
    Cpu = 1,
    Inlet = 2,
    Exhaust = 3,
    FanRpm = 4,
    System = 5
}

public enum SensorHealth
{
    Unknown = 0,
    Ok = 1,
    Warning = 2,
    Critical = 3,
    Fault = 4,
    Unavailable = 5
}

public enum ProfileChangeStatus
{
    Pending = 0,
    Applying = 1,
    Verifying = 2,
    Succeeded = 3,
    RolledBack = 4,
    RollbackUnconfirmed = 5,
    Failed = 6,
    Refused = 7,
    Interrupted = 8
}

public enum TransportMode
{
    Simulator = 0,
    Ipmitool = 1
}
