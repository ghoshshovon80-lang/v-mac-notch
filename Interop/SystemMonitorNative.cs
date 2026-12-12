using System;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VNotch.Interop;

internal enum SysmonHistoryMetric : uint
{
    Cpu = 0,
    Gpu = 1,
    Ram = 2,
    NetDownBps = 3,
    NetUpBps = 4
}

[StructLayout(LayoutKind.Sequential)]
internal struct VnSystemTelemetryV3
{
    public double CpuPercent;
    public double GpuPercent;
    public ulong RamUsedBytes;
    public ulong RamTotalBytes;
    public double RamLoadPercent;
    public double NetDownBytesPerSec;
    public double NetUpBytesPerSec;
    public double DiskReadBytesPerSec;
    public double DiskWriteBytesPerSec;
    public double PowerWatts;
    public double CpuTempCelsius;
    public double GpuTempCelsius;
    public int BatteryPercent;
    public int BatteryRemainingMinutes;
    public byte HasBattery;
    public byte IsCharging;
    public byte IsPluggedIn;
    public byte HasPowerRate;
    public uint HistoryLen;
}

internal sealed record SysmonDriveDetailDto(
    [property: JsonPropertyName("letter")] string Letter,
    [property: JsonPropertyName("totalBytes")] ulong TotalBytes,
    [property: JsonPropertyName("freeBytes")] ulong FreeBytes,
    [property: JsonPropertyName("usedPercentTenths")] ushort UsedPercentTenths);

internal sealed record SysmonProcessDetailDto(
    [property: JsonPropertyName("pid")] uint Pid,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("exePath")] string ExePath,
    [property: JsonPropertyName("cpuPercent")] double CpuPercent,
    [property: JsonPropertyName("workingSetBytes")] ulong WorkingSetBytes);

internal sealed record SysmonDetailsPayloadDto(
    [property: JsonPropertyName("drives")] SysmonDriveDetailDto[] Drives,
    [property: JsonPropertyName("processes")] SysmonProcessDetailDto[] Processes);

/// <summary>
/// SafeHandle owning a unified v3 system telemetry session in <c>vnotch_rust.dll</c>.
/// </summary>
internal sealed unsafe partial class SystemMonitorSessionSafeHandle : VNotchSafeHandle
{
    internal const int HistoryCapacity = 60;

    private SystemMonitorSessionSafeHandle()
    {
    }

    internal SystemMonitorSessionSafeHandle(nint handle)
        : base(handle)
    {
    }

    [LibraryImport(NativeAbi.RustLibraryName)]
    private static partial int vn_sysmon_v3_create(out long outHandle);

    [LibraryImport(NativeAbi.RustLibraryName)]
    private static partial int vn_sysmon_v3_destroy(long handle);

    [LibraryImport(NativeAbi.RustLibraryName)]
    private static partial int vn_sysmon_sample_v3(long handle, VnSystemTelemetryV3* outSample);

    [LibraryImport(NativeAbi.RustLibraryName)]
    private static partial int vn_sysmon_read_history_v3(
        long handle,
        uint metricKind,
        double* outBuf,
        ref uint inOutLen);

    [LibraryImport(NativeAbi.RustLibraryName)]
    private static partial int vn_sysmon_sample_details_json_v3(
        long handle,
        byte includeProcesses,
        uint topLimit,
        out VnOwnedBytes outJson);

    [LibraryImport(NativeAbi.RustLibraryName)]
    internal static partial int vn_sysmon_terminate_process_v3(uint pid);

    internal static SystemMonitorSessionSafeHandle Create()
    {
        NativeResult.RequireSuccess(vn_sysmon_v3_create(out long rawHandle), nameof(vn_sysmon_v3_create));
        return new SystemMonitorSessionSafeHandle(checked((nint)rawHandle));
    }

    internal VnSystemTelemetryV3 Sample()
    {
        ObjectDisposedException.ThrowIf(IsClosed || IsInvalid, this);
        bool addedRef = false;
        try
        {
            DangerousAddRef(ref addedRef);
            VnSystemTelemetryV3 sample = default;
            int rc = vn_sysmon_sample_v3((long)DangerousGetHandle(), &sample);
            NativeResult.RequireSuccess(rc, nameof(vn_sysmon_sample_v3));
            return sample;
        }
        finally
        {
            if (addedRef)
            {
                DangerousRelease();
            }
        }
    }

    internal int ReadHistory(SysmonHistoryMetric metric, Span<double> destination)
    {
        ObjectDisposedException.ThrowIf(IsClosed || IsInvalid, this);
        if (destination.IsEmpty)
        {
            return 0;
        }

        bool addedRef = false;
        try
        {
            DangerousAddRef(ref addedRef);
            fixed (double* ptr = destination)
            {
                uint inOutLen = (uint)Math.Min(destination.Length, HistoryCapacity);
                int rc = vn_sysmon_read_history_v3(
                    (long)DangerousGetHandle(),
                    (uint)metric,
                    ptr,
                    ref inOutLen);
                NativeResult.RequireSuccess(rc, nameof(vn_sysmon_read_history_v3));
                return checked((int)inOutLen);
            }
        }
        finally
        {
            if (addedRef)
            {
                DangerousRelease();
            }
        }
    }

    internal SysmonDetailsPayloadDto SampleDetails(bool includeProcesses, int topLimit = 5)
    {
        ObjectDisposedException.ThrowIf(IsClosed || IsInvalid, this);
        bool addedRef = false;
        VnOwnedBytes owned = default;
        try
        {
            DangerousAddRef(ref addedRef);
            int rc = vn_sysmon_sample_details_json_v3(
                (long)DangerousGetHandle(),
                includeProcesses ? (byte)1 : (byte)0,
                (uint)Math.Clamp(topLimit, 1, 20),
                out owned);
            NativeResult.RequireSuccess(rc, nameof(vn_sysmon_sample_details_json_v3));
            if (owned.Len == 0)
            {
                return new SysmonDetailsPayloadDto(Array.Empty<SysmonDriveDetailDto>(), Array.Empty<SysmonProcessDetailDto>());
            }

            return JsonSerializer.Deserialize<SysmonDetailsPayloadDto>(owned.AsSpan())
                ?? new SysmonDetailsPayloadDto(Array.Empty<SysmonDriveDetailDto>(), Array.Empty<SysmonProcessDetailDto>());
        }
        finally
        {
            owned.Free();
            if (addedRef)
            {
                DangerousRelease();
            }
        }
    }

    protected override bool ReleaseHandle() => vn_sysmon_v3_destroy((long)handle) == (int)NativeStatus.Ok;
}
