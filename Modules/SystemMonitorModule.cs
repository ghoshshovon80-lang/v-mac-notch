using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Windows.Threading;
using VNotch.Interop;
using VNotch.Models;
using VNotch.Services;

namespace VNotch.Modules;

/// <summary>
/// Tick scheduler and unified telemetry collector for the system monitor.
/// Eliminates per-tick Task.Run allocations using a reusable Channel-driven worker
/// calling batched v3 telemetry (CPU, GPU, RAM, Network, Disk, Power) in vnotch_rust.dll.
/// </summary>
public sealed class SystemMonitorModule : NotchModuleBase
{
    private const int WarmupTickDelayMs = 250;
    private const int HistoryCapacity = SystemMonitorSessionSafeHandle.HistoryCapacity;

    public override string ModuleName => "SystemMonitor";

    public override TimeSpan? TickInterval => TimeSpan.FromSeconds(1);

    private readonly object _stateLock = new();
    private readonly double[] _cpuHistory = new double[HistoryCapacity];
    private readonly double[] _gpuHistory = new double[HistoryCapacity];
    private readonly double[] _ramHistory = new double[HistoryCapacity];
    private int _generation;

    private SystemMonitorSessionSafeHandle? _sessionHandle;
    private CancellationTokenSource? _workerCts;
    private Task? _workerTask;
    private Channel<bool>? _sampleTriggerChannel;
    private Dispatcher? _dispatcher;
    private UiScheduledTimer? _warmupTimer;
    private bool _includeExtendedDetails;
    private SysmonDetailsPayloadDto? _latestDetails;
    private int _detailsTickCounter;

    public event EventHandler<SystemMonitorInfo>? StatsUpdated;
    internal event EventHandler<SysmonDetailsSnapshot>? DetailsUpdated;

    internal readonly record struct SysmonDetailsSnapshot(
        SystemMonitorInfo Info,
        double[] CpuHistory,
        double[] GpuHistory,
        double[] RamHistory,
        int HistoryCount,
        SysmonDetailsPayloadDto? Details);

    internal void SetExtendedDetailsEnabled(bool enabled)
    {
        bool changed;
        lock (_stateLock)
        {
            changed = _includeExtendedDetails != enabled;
            _includeExtendedDetails = enabled;
            if (enabled)
            {
                _detailsTickCounter = 0; // force immediate process/drive probe next sample
            }
        }

        if (changed && enabled && IsRunning)
        {
            _sampleTriggerChannel?.Writer.TryWrite(true);
        }
    }

    internal void RequestImmediateDetailsRefresh()
    {
        lock (_stateLock)
        {
            _detailsTickCounter = 0;
        }
        if (IsRunning)
        {
            _sampleTriggerChannel?.Writer.TryWrite(true);
        }
    }

    protected override void OnInitialize()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        _warmupTimer = new UiScheduledTimer(DispatcherPriority.Normal, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(WarmupTickDelayMs)
        };
        _warmupTimer.Tick += OnWarmupTick;
        _sessionHandle = SystemMonitorSessionSafeHandle.Create();
    }

    protected override void OnStart()
    {
        int activeGen;
        lock (_stateLock)
        {
            _generation++;
            activeGen = _generation;
            _detailsTickCounter = 0;
            _latestDetails = null;
        }

        StartReusableWorker(activeGen);
        _sampleTriggerChannel?.Writer.TryWrite(true);

        if (_warmupTimer != null)
        {
            _warmupTimer.Stop();
            _warmupTimer.Start();
        }
    }

    protected override void OnStop()
    {
        _warmupTimer?.Stop();
        lock (_stateLock)
        {
            _generation++;
        }
        StopReusableWorker();
        base.OnStop();
    }

    protected override void OnDispose()
    {
        if (_warmupTimer != null)
        {
            _warmupTimer.Tick -= OnWarmupTick;
            _warmupTimer.Dispose();
            _warmupTimer = null;
        }
        StopReusableWorker();
        _sessionHandle?.Dispose();
        _sessionHandle = null;
        base.OnDispose();
    }

    private void OnWarmupTick(object? sender, EventArgs e)
    {
        _warmupTimer?.Stop();
        if (IsRunning)
        {
            Tick();
        }
    }

    protected override void OnTick()
    {
        _sampleTriggerChannel?.Writer.TryWrite(true);
    }

    private void StartReusableWorker(int generation)
    {
        StopReusableWorker();
        _sampleTriggerChannel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest
        });
        _workerCts = new CancellationTokenSource();
        CancellationToken ct = _workerCts.Token;
        ChannelReader<bool> reader = _sampleTriggerChannel.Reader;
        _workerTask = Task.Run(() => WorkerLoopAsync(generation, reader, ct), CancellationToken.None);
    }

    private void StopReusableWorker()
    {
        _sampleTriggerChannel?.Writer.TryComplete();
        _sampleTriggerChannel = null;
        if (_workerCts != null)
        {
            try
            {
                _workerCts.Cancel();
            }
            catch
            {
                // Cancellation source already disposed
            }
            _workerCts.Dispose();
            _workerCts = null;
        }
        _workerTask = null;
    }

    private async Task WorkerLoopAsync(int generation, ChannelReader<bool> reader, CancellationToken ct)
    {
        try
        {
            while (await reader.WaitToReadAsync(ct).ConfigureAwait(false))
            {
                while (reader.TryRead(out _))
                {
                }
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                RunBatchedSample(generation);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on stop
        }
        catch (Exception ex)
        {
            RuntimeLog.Log("SYSTEM-MONITOR", ex.Message);
        }
    }

    private void RunBatchedSample(int generation)
    {
        SystemMonitorSessionSafeHandle? session = _sessionHandle;
        if (session is null or { IsInvalid: true } or { IsClosed: true })
        {
            return;
        }

        VnSystemTelemetryV3 raw;
        bool fetchExtended;
        int tickIndex;
        lock (_stateLock)
        {
            if (generation != _generation)
            {
                return;
            }
            fetchExtended = _includeExtendedDetails;
            tickIndex = _detailsTickCounter++;
        }

        try
        {
            raw = session.Sample();
        }
        catch (Exception ex)
        {
            RuntimeLog.Log("SYSTEM-MONITOR", ex.Message);
            return;
        }

        var info = new SystemMonitorInfo
        {
            CpuPercent = raw.CpuPercent,
            GpuPercent = raw.GpuPercent,
            RamUsedBytes = raw.RamUsedBytes,
            RamTotalBytes = raw.RamTotalBytes,
            RamPercent = raw.RamLoadPercent,
            NetDownBytesPerSec = raw.NetDownBytesPerSec,
            NetUpBytesPerSec = raw.NetUpBytesPerSec,
            DiskReadBytesPerSec = raw.DiskReadBytesPerSec,
            DiskWriteBytesPerSec = raw.DiskWriteBytesPerSec,
            PowerWatts = raw.PowerWatts,
            CpuTempCelsius = raw.CpuTempCelsius,
            GpuTempCelsius = raw.GpuTempCelsius,
            BatteryPercent = raw.BatteryPercent,
            BatteryRemainingMinutes = raw.BatteryRemainingMinutes,
            HasBattery = raw.HasBattery != 0,
            IsCharging = raw.IsCharging != 0,
            IsPluggedIn = raw.IsPluggedIn != 0,
            HasPowerRate = raw.HasPowerRate != 0
        };

        SysmonDetailsPayloadDto? detailsSnapshot = null;
        int histCount = 0;
        if (fetchExtended)
        {
            try
            {
                histCount = session.ReadHistory(SysmonHistoryMetric.Cpu, _cpuHistory);
                _ = session.ReadHistory(SysmonHistoryMetric.Gpu, _gpuHistory);
                _ = session.ReadHistory(SysmonHistoryMetric.Ram, _ramHistory);
                if (tickIndex % 2 == 0 || _latestDetails == null)
                {
                    detailsSnapshot = session.SampleDetails(includeProcesses: true, topLimit: 5);
                }
            }
            catch (Exception ex)
            {
                RuntimeLog.Log("SYSTEM-MONITOR-DETAILS", ex.Message);
            }
        }

        double[]? cpuCopy = null;
        double[]? gpuCopy = null;
        double[]? ramCopy = null;
        lock (_stateLock)
        {
            if (generation != _generation)
            {
                return;
            }
            if (detailsSnapshot != null)
            {
                _latestDetails = detailsSnapshot;
            }
            else
            {
                detailsSnapshot = _latestDetails;
            }
            if (fetchExtended)
            {
                cpuCopy = _cpuHistory[..histCount];
                gpuCopy = _gpuHistory[..histCount];
                ramCopy = _ramHistory[..histCount];
            }
        }

        Dispatcher? dispatcher = _dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted)
        {
            return;
        }

        dispatcher.BeginInvoke(() =>
        {
            if (!IsRunning)
            {
                return;
            }
            lock (_stateLock)
            {
                if (generation != _generation)
                {
                    return;
                }
            }

            StatsUpdated?.Invoke(this, info);
            if (fetchExtended && cpuCopy != null && gpuCopy != null && ramCopy != null)
            {
                DetailsUpdated?.Invoke(
                    this,
                    new SysmonDetailsSnapshot(info, cpuCopy, gpuCopy, ramCopy, histCount, detailsSnapshot));
            }
        });
    }
}
