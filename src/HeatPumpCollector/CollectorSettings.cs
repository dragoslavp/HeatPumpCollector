namespace HeatPumpCollector;

public sealed class CollectorSettings
{
    public string DeviceCode { get; set; } = "TP01";
    public string Host { get; set; } = "192.168.100.94";
    public int Port { get; set; } = 8899;
    public byte UnitId { get; set; } = 1;
    public int IntervalSeconds { get; set; } = 15;
    public int ModbusTimeoutSeconds { get; set; } = 3;
    public int InterRequestDelayMilliseconds { get; set; } = 100;
    public string SpoolDirectory { get; set; } =
        @"C:\ProgramData\HeatPumpCollector\spool";
}
