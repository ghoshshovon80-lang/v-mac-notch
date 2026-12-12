namespace VNotch.Models;

public class SystemMonitorInfo
{
    public double CpuPercent { get; set; }
    public double GpuPercent { get; set; }
    public ulong RamUsedBytes { get; set; }
    public ulong RamTotalBytes { get; set; }
    public double RamPercent { get; set; }
    public double NetDownBytesPerSec { get; set; }
    public double NetUpBytesPerSec { get; set; }
    public double DiskReadBytesPerSec { get; set; }
    public double DiskWriteBytesPerSec { get; set; }
    public double PowerWatts { get; set; }
    public double CpuTempCelsius { get; set; } = double.NaN;
    public double GpuTempCelsius { get; set; } = double.NaN;
    public int BatteryPercent { get; set; } = -1;
    public int BatteryRemainingMinutes { get; set; } = -1;
    public bool HasBattery { get; set; }
    public bool IsCharging { get; set; }
    public bool IsPluggedIn { get; set; }
    public bool HasPowerRate { get; set; }
}
