using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using VNotch.Interop;
using VNotch.Models;

namespace VNotch.Controls;

/// <summary>
/// Lazy-loaded System Monitor detail view displaying zero-alloc sparklines, drive pills, and top-5 processes.
/// </summary>
public sealed partial class SystemMonitorDetailsPanel : UserControl
{
    private const double SparklineWidth = 178.0;
    private const double SparklineHeight = 20.0;

    private readonly Point[] _sparkPoints = new Point[SystemMonitorSessionSafeHandle.HistoryCapacity];
    private readonly Action _requestRefresh;

    internal sealed record DrivePillItem(string Letter, string Header, string SubLabel);

    internal sealed record ProcessConsumerItem(uint Pid, string Name, string ExePath, string CpuText, string RamText);

    public SystemMonitorDetailsPanel(Action requestRefresh)
    {
        ArgumentNullException.ThrowIfNull(requestRefresh);
        _requestRefresh = requestRefresh;
        InitializeComponent();
    }

    internal void UpdateTelemetry(
        SystemMonitorInfo info,
        ReadOnlySpan<double> cpuHistory,
        ReadOnlySpan<double> gpuHistory,
        SysmonDetailsPayloadDto? details)
    {
        CpuDetailValue.Text = double.IsFinite(info.CpuTempCelsius)
            ? $"{info.CpuPercent:0}% · {info.CpuTempCelsius:0}°C"
            : $"{info.CpuPercent:0}%";
        double diskTotalMB = (info.DiskReadBytesPerSec + info.DiskWriteBytesPerSec) / (1024.0 * 1024.0);
        GpuDiskDetailValue.Text = double.IsFinite(info.GpuTempCelsius)
            ? $"{info.GpuPercent:0}% · {info.GpuTempCelsius:0}°C · {diskTotalMB:0.0} MB/s"
            : $"{info.GpuPercent:0}% · {diskTotalMB:0.0} MB/s";
        PowerSummaryText.Text = FormatPowerSummary(info);

        CpuSparklinePath.Data = BuildFrozenSparklineGeometry(cpuHistory, 100.0);
        GpuSparklinePath.Data = BuildFrozenSparklineGeometry(gpuHistory, 100.0);

        if (details != null)
        {
            var drives = new List<DrivePillItem>(details.Drives.Length);
            foreach (var d in details.Drives)
            {
                double freeGb = d.FreeBytes / (1024.0 * 1024.0 * 1024.0);
                double usedPct = d.UsedPercentTenths / 10.0;
                drives.Add(new DrivePillItem(
                    d.Letter,
                    $"{d.Letter}: {usedPct:0}%",
                    $"{freeGb:0.#} GB free"));
            }
            DrivesList.ItemsSource = drives;

            var procs = new List<ProcessConsumerItem>(details.Processes.Length);
            foreach (var p in details.Processes)
            {
                double mb = p.WorkingSetBytes / (1024.0 * 1024.0);
                procs.Add(new ProcessConsumerItem(
                    p.Pid,
                    p.Name,
                    p.ExePath,
                    $"{p.CpuPercent:0.0}%",
                    $"{mb:0} MB"));
            }
            ProcessesList.ItemsSource = procs;
        }
    }

    private Geometry? BuildFrozenSparklineGeometry(ReadOnlySpan<double> samples, double maxScale)
    {
        int count = Math.Min(samples.Length, _sparkPoints.Length);
        if (count < 2 || maxScale <= 0)
        {
            return null;
        }

        double stepX = SparklineWidth / Math.Max(1, count - 1);
        for (int i = 0; i < count; i++)
        {
            double val = Math.Clamp(samples[i], 0.0, maxScale);
            double x = i * stepX;
            double y = SparklineHeight - (val / maxScale) * (SparklineHeight - 2.0) - 1.0;
            _sparkPoints[i] = new Point(x, y);
        }

        var geom = new StreamGeometry();
        using (StreamGeometryContext ctx = geom.Open())
        {
            ctx.BeginFigure(_sparkPoints[0], isFilled: false, isClosed: false);
            for (int i = 1; i < count; i++)
            {
                ctx.LineTo(_sparkPoints[i], isStroked: true, isSmoothJoin: true);
            }
        }
        geom.Freeze();
        return geom;
    }

    private static string FormatPowerSummary(SystemMonitorInfo info)
    {
        if (!info.HasBattery)
        {
            return info.HasPowerRate && Math.Abs(info.PowerWatts) > 0.1
                ? $"{Math.Abs(info.PowerWatts):0.0} W AC"
                : "AC Power";
        }

        string status = info.IsCharging ? "Charging" : (info.IsPluggedIn ? "Plugged" : "Battery");
        string watts = info.HasPowerRate ? $" · {Math.Abs(info.PowerWatts):0.0}W" : string.Empty;
        string eta = info.BatteryRemainingMinutes > 0
            ? $" · {info.BatteryRemainingMinutes / 60}h {info.BatteryRemainingMinutes % 60}m"
            : string.Empty;
        return $"{info.BatteryPercent}% {status}{watts}{eta}";
    }

    private void RevealProcess_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement { Tag: ProcessConsumerItem proc }) return;
        if (string.IsNullOrWhiteSpace(proc.ExePath) || !File.Exists(proc.ExePath)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{proc.ExePath}\"")
            {
                UseShellExecute = true
            });
        }
        catch
        {
            // Explorer launch failure is non-fatal
        }
    }

    private void EndProcess_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement { Tag: ProcessConsumerItem proc }) return;
        MessageBoxResult confirm = MessageBox.Show(
            $"End task \"{proc.Name}\" (PID {proc.Pid})?\nUnsaved data in that process will be lost.",
            "Confirm End Task",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        if (confirm != MessageBoxResult.Yes) return;

        int rc = SystemMonitorSessionSafeHandle.vn_sysmon_terminate_process_v3(proc.Pid);
        if (rc == (int)NativeStatus.Ok)
        {
            _requestRefresh();
        }
        else
        {
            MessageBox.Show(
                $"Unable to terminate \"{proc.Name}\" (PID {proc.Pid}). Elevated privileges may be required.",
                "End Task Failed",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }
}
