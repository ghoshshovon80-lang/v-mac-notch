using System;

namespace VNotch.Models;

internal enum FocusLivePhase
{
    Idle = 0,
    Focus = 1,
    ShortBreak = 2,
    LongBreak = 3,
    Completed = 4
}

internal readonly record struct FocusLiveActivitySnapshot(
    bool IsActive,
    FocusLivePhase Phase,
    string PhaseBadge,
    string FormattedRemaining,
    double ProgressFraction,
    int CompletedFocusCycles,
    bool AutoWhiteNoiseEnabled);

/// <summary>
/// Pure state tracker for the Focus / Pomodoro live activity pill and break cycles.
/// </summary>
internal sealed class FocusLiveActivityTracker
{
    internal const int DefaultFocusMinutes = 25;
    internal const int DefaultShortBreakMinutes = 5;
    internal const int DefaultLongBreakMinutes = 15;
    internal const int CyclesBeforeLongBreak = 4;

    private FocusLivePhase _phase = FocusLivePhase.Idle;
    private TimeSpan _totalDuration = TimeSpan.FromMinutes(DefaultFocusMinutes);
    private TimeSpan _remaining = TimeSpan.Zero;
    private int _completedFocusCycles;

    public bool AutoStartWhiteNoise { get; set; }
    public FocusLivePhase Phase => _phase;
    public int CompletedFocusCycles => _completedFocusCycles;
    public bool IsActive => _phase is FocusLivePhase.Focus or FocusLivePhase.ShortBreak or FocusLivePhase.LongBreak;

    public void StartSession(TimeSpan duration, FocusLivePhase phase = FocusLivePhase.Focus)
    {
        TimeSpan safeDuration = duration > TimeSpan.Zero ? duration : TimeSpan.FromMinutes(DefaultFocusMinutes);
        _phase = phase;
        _totalDuration = safeDuration;
        _remaining = safeDuration;
    }

    public void UpdateRemaining(TimeSpan remaining)
    {
        if (!IsActive)
        {
            return;
        }

        _remaining = remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining;
    }

    public FocusLivePhase NotifyCompleted(out TimeSpan suggestedNextDuration)
    {
        if (_phase == FocusLivePhase.Focus)
        {
            _completedFocusCycles++;
            bool longBreak = _completedFocusCycles % CyclesBeforeLongBreak == 0;
            suggestedNextDuration = TimeSpan.FromMinutes(longBreak ? DefaultLongBreakMinutes : DefaultShortBreakMinutes);
            _phase = FocusLivePhase.Completed;
            _remaining = TimeSpan.Zero;
            return longBreak ? FocusLivePhase.LongBreak : FocusLivePhase.ShortBreak;
        }

        _phase = FocusLivePhase.Completed;
        _remaining = TimeSpan.Zero;
        suggestedNextDuration = TimeSpan.FromMinutes(DefaultFocusMinutes);
        return FocusLivePhase.Focus;
    }

    public void Reset()
    {
        _phase = FocusLivePhase.Idle;
        _remaining = TimeSpan.Zero;
    }

    public FocusLiveActivitySnapshot Snapshot()
    {
        double progress = ComputeProgress(_totalDuration, _remaining);
        string badge = _phase switch
        {
            FocusLivePhase.Focus => "FOCUS",
            FocusLivePhase.ShortBreak => "BREAK",
            FocusLivePhase.LongBreak => "LONG",
            FocusLivePhase.Completed => "DONE",
            _ => string.Empty
        };

        return new FocusLiveActivitySnapshot(
            IsActive,
            _phase,
            badge,
            FormatRemaining(_remaining),
            progress,
            _completedFocusCycles,
            AutoStartWhiteNoise);
    }

    internal static double ComputeProgress(TimeSpan total, TimeSpan remaining)
    {
        if (total <= TimeSpan.Zero)
        {
            return 1.0;
        }

        double totalSecs = total.TotalSeconds;
        double remSecs = Math.Clamp(remaining.TotalSeconds, 0.0, totalSecs);
        return Math.Clamp((totalSecs - remSecs) / totalSecs, 0.0, 1.0);
    }

    internal static string FormatRemaining(TimeSpan remaining)
    {
        TimeSpan clamped = remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining;
        int totalMinutes = (int)Math.Floor(clamped.TotalMinutes);
        int seconds = clamped.Seconds;
        return $"{totalMinutes:00}:{seconds:00}";
    }
}
