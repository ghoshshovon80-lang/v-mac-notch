using System;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using VNotch.Controllers;
using VNotch.Models;
using VNotch.Services;
using VNotch.Services.Clipboard;

namespace VNotch;

public partial class MainWindow
{
    private readonly FocusLiveActivityTracker _focusTracker = new();
    private readonly SolidColorBrush _lockHudDotBrush = new(Color.FromRgb(0x30, 0xD1, 0x58));
    private static readonly SolidColorBrush _hardwareCoolBrush = CreateFrozenBrush(0x30, 0xD1, 0x58);
    private static readonly SolidColorBrush _hardwareWarmBrush = CreateFrozenBrush(0xFF, 0x9F, 0x0A);
    private static readonly SolidColorBrush _hardwareHotBrush = CreateFrozenBrush(0xFF, 0x45, 0x3A);
    private static readonly SolidColorBrush _hardwareMutedBrush = CreateFrozenBrush(0x8E, 0x8E, 0x93);
    private static readonly SolidColorBrush _hardwareAcBrush = CreateFrozenBrush(0x0A, 0x84, 0xFF);
    private DispatcherTimer? _lockHudHideTimer;
    private bool _focusWhiteNoiseAutoStarted;
    private SystemMonitorInfo? _latestHardwareStats;
    private ClipboardHistoryStore? _clipboardStoreForQuickAccess;
    private int _quickAccessRefreshVersion;

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void InitializeEnhancements()
    {
        if (LockKeyHudDot != null)
        {
            LockKeyHudDot.Background = _lockHudDotBrush;
        }

        if (_spotlightController is SpotlightController concreteSpotlight)
        {
            concreteSpotlight.KeepLockHudHookAlive = true;
            concreteSpotlight.LockKeyHudChanged += OnLockKeyHudChanged;
        }

        if (CountdownWidget != null)
        {
            CountdownWidget.Completed += OnFocusCountdownCompleted;
            CountdownWidget.Controller.Tick += OnFocusCountdownTick;
        }
    }

    private void DisposeEnhancements()
    {
        if (_spotlightController is SpotlightController concreteSpotlight)
        {
            concreteSpotlight.LockKeyHudChanged -= OnLockKeyHudChanged;
        }

        if (CountdownWidget != null)
        {
            CountdownWidget.Completed -= OnFocusCountdownCompleted;
            CountdownWidget.Controller.Tick -= OnFocusCountdownTick;
        }

        _lockHudHideTimer?.Stop();
        _lockHudHideTimer = null;

        if (_clipboardStoreForQuickAccess != null)
        {
            _clipboardStoreForQuickAccess.Changed -= OnClipboardStoreChangedForQuickAccess;
            _clipboardStoreForQuickAccess = null;
        }
    }

    private void OnLockKeyHudChanged(LockKeyHudEventArgs evt)
    {
        if (_cleanedUp || LockKeyHudPill == null || LockKeyHudLabel == null)
        {
            return;
        }

        // Do not cover high-priority greeting overlay
        if (GreetingOverlay?.Visibility == Visibility.Visible)
        {
            return;
        }

        (string label, Color dotColor) = evt.ChangedKind switch
        {
            1 => (evt.CapsLock ? "CAPS ON" : "CAPS OFF",
                  evt.CapsLock ? Color.FromRgb(0x30, 0xD1, 0x58) : Color.FromRgb(0x8E, 0x8E, 0x93)),
            2 => (evt.NumLock ? "NUM ON" : "NUM OFF",
                  evt.NumLock ? Color.FromRgb(0x30, 0xD1, 0x58) : Color.FromRgb(0x8E, 0x8E, 0x93)),
            _ => (string.IsNullOrWhiteSpace(evt.LayoutCode) ? "INPUT" : evt.LayoutCode.ToUpperInvariant(),
                  Color.FromRgb(0x0A, 0x84, 0xFF))
        };

        _lockHudDotBrush.Color = dotColor;
        LockKeyHudLabel.Text = label;
        LockKeyHudPill.BeginAnimation(OpacityProperty, null);
        LockKeyHudPill.Visibility = Visibility.Visible;
        LockKeyHudPill.Opacity = 1.0;

        _lockHudHideTimer ??= new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(1500)
        };
        _lockHudHideTimer.Stop();
        _lockHudHideTimer.Tick -= LockHudHideTimer_Tick;
        _lockHudHideTimer.Tick += LockHudHideTimer_Tick;
        _lockHudHideTimer.Start();
    }

    private void LockHudHideTimer_Tick(object? sender, EventArgs e)
    {
        _lockHudHideTimer?.Stop();
        if (_cleanedUp || LockKeyHudPill == null)
        {
            return;
        }

        var fade = new DoubleAnimation(1.0, 0.0, new Duration(TimeSpan.FromMilliseconds(220)));
        fade.Completed += (_, _) =>
        {
            if (LockKeyHudPill.Opacity <= 0.02)
            {
                LockKeyHudPill.Visibility = Visibility.Collapsed;
            }
        };
        LockKeyHudPill.BeginAnimation(OpacityProperty, fade);
    }

    private void OnFocusCountdownTick(object? sender, EventArgs e)
    {
        if (_cleanedUp || _viewModel?.Timer == null || FocusLiveActivityPill == null)
        {
            return;
        }

        var timer = _viewModel.Timer;
        if (!timer.IsRunning)
        {
            if (_focusTracker.IsActive)
            {
                _focusTracker.Reset();
                UpdateFocusLiveActivityVisuals();
            }
            return;
        }

        if (!_focusTracker.IsActive)
        {
            _focusTracker.StartSession(timer.Duration, FocusLivePhase.Focus);
            if (_focusTracker.AutoStartWhiteNoise && !WhiteNoiseService.IsPlaying && WhiteNoiseService.Catalog.Count > 0)
            {
                _focusWhiteNoiseAutoStarted = true;
                WhiteNoiseService.Play(WhiteNoiseService.Catalog[0].Kind);
            }
        }

        _focusTracker.UpdateRemaining(timer.Remaining);
        UpdateFocusLiveActivityVisuals();
    }

    private void OnFocusCountdownCompleted(object? sender, EventArgs e)
    {
        if (_focusWhiteNoiseAutoStarted)
        {
            _focusWhiteNoiseAutoStarted = false;
            if (WhiteNoiseService.IsPlaying)
            {
                WhiteNoiseService.Pause();
            }
        }
        _focusTracker.NotifyCompleted(out _);
        UpdateFocusLiveActivityVisuals();
    }

    private void UpdateFocusLiveActivityVisuals()
    {
        if (FocusLiveActivityPill == null || FocusLivePhaseText == null || FocusLiveCountdownText == null || FocusLiveProgressBar == null)
        {
            return;
        }

        FocusLiveActivitySnapshot snap = _focusTracker.Snapshot();
        if (!snap.IsActive)
        {
            FocusLiveActivityPill.Visibility = Visibility.Collapsed;
            FocusLiveActivityPill.Opacity = 0;
            if (CollapsedHardwarePanel != null)
            {
                CollapsedHardwarePanel.Visibility = Visibility.Visible;
                SyncIdleCollapsedHardwareWidth();
            }
            return;
        }

        FocusLivePhaseText.Text = snap.PhaseBadge;
        FocusLiveCountdownText.Text = snap.FormattedRemaining;
        FocusLiveProgressBar.Width = Math.Clamp(snap.ProgressFraction * 28.0, 0.0, 28.0);
        if (CollapsedHardwarePanel != null)
        {
            CollapsedHardwarePanel.Visibility = Visibility.Collapsed;
        }
        FocusLiveActivityPill.Visibility = Visibility.Visible;
        FocusLiveActivityPill.Opacity = 1.0;
    }

    private void FocusLiveActivityPill_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!_isExpanded)
        {
            ExpandNotch();
        }
        if (!_isTimerView && !_isAnimating)
        {
            SwitchToTimerView();
        }
    }

    private void SystemMonitorWidget_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (SystemMonitorDetailsPopup == null)
        {
            return;
        }

        if (SystemMonitorWidgetContent != null)
        {
            SystemMonitorDetailsPopup.PlacementTarget = SystemMonitorWidgetContent;
        }
        bool open = !SystemMonitorDetailsPopup.IsOpen;
        _systemMonitorModule.SetExtendedDetailsEnabled(open);
        SystemMonitorDetailsPopup.IsOpen = open;
    }

    private void SystemMonitorDetailsPopup_Closed(object? sender, EventArgs e)
    {
        _systemMonitorModule.SetExtendedDetailsEnabled(false);
    }

    internal void UpdateMainHardwareTelemetry(SystemMonitorInfo? info, BatteryInfo? battery)
    {
        if (info != null)
        {
            _latestHardwareStats = info;
        }

        var stats = info ?? _latestHardwareStats;
        var activeBattery = battery ?? _displayedBattery;

        string batteryText;
        SolidColorBrush batteryBrush;
        double batteryFillWidth;

        if (activeBattery is { HasBattery: true } bat)
        {
            string prefix = bat.IsPowerConnected ? "⚡ " : string.Empty;
            batteryText = $"{prefix}{bat.Percentage}%";
            batteryBrush = GetBatteryBrush(bat.Percentage);
            batteryFillWidth = Math.Clamp(bat.Percentage / 100.0 * 9.8, 1.6, 9.8);
        }
        else if (stats is { HasBattery: true } sBat && sBat.BatteryPercent >= 0)
        {
            string prefix = (sBat.IsPluggedIn || sBat.IsCharging) ? "⚡ " : string.Empty;
            batteryText = $"{prefix}{sBat.BatteryPercent}%";
            batteryBrush = GetBatteryBrush(sBat.BatteryPercent);
            batteryFillWidth = Math.Clamp(sBat.BatteryPercent / 100.0 * 9.8, 1.6, 9.8);
        }
        else
        {
            batteryText = "AC";
            batteryBrush = _hardwareAcBrush;
            batteryFillWidth = 9.8;
        }

        string expandedCpuText;
        string cpuText;
        SolidColorBrush cpuBrush;
        if (stats != null && double.IsFinite(stats.CpuTempCelsius))
        {
            double rounded = Math.Round(stats.CpuTempCelsius);
            cpuText = $"CPU {rounded:0}°C";
            expandedCpuText = $"C {rounded:0}°";
            cpuBrush = GetThermalBrush(stats.CpuTempCelsius);
        }
        else
        {
            cpuText = "CPU --°C";
            expandedCpuText = "C --°";
            cpuBrush = _hardwareMutedBrush;
        }

        string expandedGpuText;
        string gpuText;
        SolidColorBrush gpuBrush;
        if (stats != null && double.IsFinite(stats.GpuTempCelsius))
        {
            double rounded = Math.Round(stats.GpuTempCelsius);
            gpuText = $"GPU {rounded:0}°C";
            expandedGpuText = $"G {rounded:0}°";
            gpuBrush = GetThermalBrush(stats.GpuTempCelsius);
        }
        else
        {
            gpuText = "GPU --°C";
            expandedGpuText = "G --°";
            gpuBrush = _hardwareMutedBrush;
        }

        if (HardwareBatteryText != null && HardwareBatteryDot != null)
        {
            HardwareBatteryText.Text = batteryText;
            HardwareBatteryDot.Background = batteryBrush;
        }
        if (HardwareCpuTempText != null && HardwareCpuTempDot != null)
        {
            HardwareCpuTempText.Text = expandedCpuText;
            HardwareCpuTempDot.Background = cpuBrush;
        }
        if (HardwareGpuTempText != null && HardwareGpuTempDot != null)
        {
            HardwareGpuTempText.Text = expandedGpuText;
            HardwareGpuTempDot.Background = gpuBrush;
        }

        if (CollapsedBatteryText != null && CollapsedBatteryFillRect != null)
        {
            CollapsedBatteryText.Text = batteryText;
            CollapsedBatteryFillRect.Width = batteryFillWidth;
            CollapsedBatteryFillRect.Fill = batteryBrush;
        }
        if (CollapsedCpuTempText != null && CollapsedCpuIconPath != null)
        {
            CollapsedCpuTempText.Text = cpuText;
            CollapsedCpuIconPath.Stroke = cpuBrush;
        }
        if (CollapsedGpuTempText != null && CollapsedGpuIconPath != null)
        {
            CollapsedGpuTempText.Text = gpuText;
            CollapsedGpuIconPath.Stroke = gpuBrush;
        }

        SyncIdleCollapsedHardwareWidth();
    }

    private void SyncIdleCollapsedHardwareWidth()
    {
        if (_cleanedUp || _isExpanded || _isAnimating || _isMusicCompactMode) return;
        if (_compactPillArbiter.ActiveSlot != CompactPillSlot.None) return;
        if (CollapsedContent?.Visibility != Visibility.Visible || NotchBorder == null) return;

        double targetWidth = GetCollapsedWidth();
        if (Math.Abs(targetWidth - _collapsedWidth) >= 1.0 ||
            Math.Abs((double.IsFinite(NotchBorder.Width) ? NotchBorder.Width : 0.0) - targetWidth) >= 1.0)
        {
            _collapsedWidth = targetWidth;
            NotchBorder.BeginAnimation(WidthProperty, null);
            NotchBorder.Width = _collapsedWidth;
            UpdateNotchClip();
        }
    }

    private static SolidColorBrush GetBatteryBrush(int percentage)
    {
        if (percentage <= 20) return _hardwareHotBrush;
        if (percentage <= 40) return _hardwareWarmBrush;
        return _hardwareCoolBrush;
    }

    private static SolidColorBrush GetThermalBrush(double celsius)
    {
        if (celsius >= 82.0) return _hardwareHotBrush;
        if (celsius >= 65.0) return _hardwareWarmBrush;
        return _hardwareCoolBrush;
    }

    private void MainHardwareTelemetryStrip_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (SystemMonitorDetailsPopup == null)
        {
            return;
        }

        if (!_systemMonitorModule.IsRunning)
        {
            _systemMonitorModule.Start();
        }

        SystemMonitorDetailsPopup.PlacementTarget = MainHardwareTelemetryStrip ?? (UIElement)this;
        bool open = !SystemMonitorDetailsPopup.IsOpen;
        _systemMonitorModule.SetExtendedDetailsEnabled(open);
        SystemMonitorDetailsPopup.IsOpen = open;
    }

    internal void AttachQuickAccessClipboardStore(ClipboardHistoryStore? store)
    {
        if (ReferenceEquals(_clipboardStoreForQuickAccess, store))
        {
            RefreshQuickAccessStrip();
            return;
        }

        if (_clipboardStoreForQuickAccess != null)
        {
            _clipboardStoreForQuickAccess.Changed -= OnClipboardStoreChangedForQuickAccess;
        }

        _clipboardStoreForQuickAccess = store;
        if (store != null)
        {
            store.Changed += OnClipboardStoreChangedForQuickAccess;
        }

        RefreshQuickAccessStrip();
    }

    private void OnClipboardStoreChangedForQuickAccess()
    {
        if (_cleanedUp) return;
        Dispatcher.BeginInvoke(RefreshQuickAccessStrip);
    }

    internal void RefreshQuickAccessStrip()
    {
        if (_cleanedUp) return;

        var store = _clipboardStoreForQuickAccess ?? _clipboardHistory?.Store;
        if (store == null)
        {
            if (QuickClipboardPreviewText != null) QuickClipboardPreviewText.Text = "History";
            if (QuickFileShelfCountText != null) QuickFileShelfCountText.Text = "Drop files";
            return;
        }

        var counts = store.GetCategoryCounts();
        int filesCount = counts.TryGetValue("Files", out int fc) ? fc : 0;
        int totalCount = counts.TryGetValue("All", out int ac) ? ac : 0;

        if (QuickFileShelfCountText != null)
        {
            QuickFileShelfCountText.Text = filesCount switch
            {
                0 => "Drop files",
                1 => "1 file",
                _ => $"{filesCount} files"
            };
        }

        int version = Interlocked.Increment(ref _quickAccessRefreshVersion);
        _ = UpdateQuickClipboardPreviewAsync(store, totalCount, version);
    }

    private async System.Threading.Tasks.Task UpdateQuickClipboardPreviewAsync(
        ClipboardHistoryStore store,
        int totalCount,
        int version)
    {
        try
        {
            var page = await store.SearchCardsAsync(string.Empty, "All", 0, 1).ConfigureAwait(false);
            string label;
            if (page.Cards.Count > 0)
            {
                var entry = page.Cards[0].Entry;
                string raw = entry.IsSensitive
                    ? "Protected item"
                    : !string.IsNullOrWhiteSpace(entry.Title)
                        ? entry.Title
                        : entry.Preview;
                label = string.IsNullOrWhiteSpace(raw)
                    ? $"{totalCount} saved"
                    : raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
            }
            else
            {
                label = totalCount > 0 ? $"{totalCount} saved" : "History";
            }

            if (_cleanedUp || version != Volatile.Read(ref _quickAccessRefreshVersion)) return;

            await Dispatcher.InvokeAsync(() =>
            {
                if (!_cleanedUp &&
                    version == Volatile.Read(ref _quickAccessRefreshVersion) &&
                    QuickClipboardPreviewText != null)
                {
                    QuickClipboardPreviewText.Text = label;
                }
            });
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    private void QuickClipboardPill_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_cleanedUp || _isAnimating) return;

        ClipboardTrayView.SelectCategory("All");
        _transitionCoordinator.RequestView(NotchView.Secondary, "QuickClipboardPill");
    }

    private void QuickFileShelfPill_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_cleanedUp || _isAnimating) return;

        ClipboardTrayView.SelectCategory("Files");
        _transitionCoordinator.RequestView(NotchView.Secondary, "QuickFileShelfPill");
    }

    private void QuickFileShelfPill_DragEnter(object sender, DragEventArgs e)
    {
        e.Handled = true;
        bool valid = _clipboardHistory?.IsDragging != true && ClipboardDropReader.Supports(e.Data);
        e.Effects = valid ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private void QuickFileShelfPill_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        bool valid = _clipboardHistory?.IsDragging != true && ClipboardDropReader.Supports(e.Data);
        e.Effects = valid ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private void QuickFileShelfPill_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_cleanedUp || _clipboardHistory == null || _clipboardHistory.IsDragging || !ClipboardDropReader.Supports(e.Data))
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        e.Effects = DragDropEffects.Copy;
        ClipboardTrayView.SelectCategory("Files");
        _transitionCoordinator.RequestView(NotchView.Secondary, "QuickFileShelfDrop");
        _clipboardHistory.ImportDropAsync(e.Data, "Files").SafeFireAndForget("QUICK-SHELF-DROP");
    }
}
