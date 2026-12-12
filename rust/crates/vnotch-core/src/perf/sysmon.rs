//! Pure safe system monitor smoothing, rate calculation, and memory normalization (`vn_sysmon_*`).

use crate::VnCoreError;

const MIN_CPU_SAMPLE_MS: f64 = 50.0;
const MIN_NET_SAMPLE_SECONDS: f64 = 0.1;
const MIN_DISK_SAMPLE_SECONDS: f64 = 0.1;
const CPU_SMOOTHING: f64 = 0.85;

/// Fixed sample capacity for per-metric system monitor sparkline ring buffers.
pub const SYSMON_HISTORY_CAPACITY: usize = 60;

/// Persistent CPU and network sampling state (`vn_sysmon_*`).
#[derive(Debug, Clone, Copy, Default, PartialEq)]
pub struct SystemMonitorState {
    /// Previous idle 100ns counter.
    pub last_idle: u64,
    /// Previous kernel 100ns counter.
    pub last_kernel: u64,
    /// Previous user 100ns counter.
    pub last_user: u64,
    /// QPC ticks at last CPU sample.
    pub last_cpu_qpc: i64,
    /// Exponentially smoothed CPU utilization percent `[0.0, 100.0]`.
    pub smoothed_cpu: f64,
    /// Whether at least one non-zero CPU delta has been observed.
    pub has_cpu_measurement: bool,
    /// Previous sum of received octets across active physical interfaces.
    pub last_recv_bytes: u64,
    /// Previous sum of sent octets across active physical interfaces.
    pub last_sent_bytes: u64,
    /// QPC ticks at last network sample.
    pub last_net_qpc: i64,
    /// Most recent download rate in bytes/second.
    pub down_bytes_per_sec: f64,
    /// Most recent upload rate in bytes/second.
    pub up_bytes_per_sec: f64,
}

/// Aggregated counters across non-loopback, non-tunnel `IfOperStatusUp` interfaces.
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct NetworkInterfaceTotals {
    /// Total received octets.
    pub received: u64,
    /// Total transmitted octets.
    pub sent: u64,
    /// True if at least one qualifying interface is up.
    pub any_up: bool,
}

/// Normalized physical and installed RAM counters (`vn_sysmon_read_memory`).
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct SystemMemoryInfo {
    /// Total OS-visible physical memory in bytes.
    pub total_physical: u64,
    /// Available physical memory in bytes.
    pub available_physical: u64,
    /// Physically installed RAM in bytes (`0` when not queried/unavailable).
    pub installed_physical: u64,
    /// OS memory load percentage `[0, 100]`.
    pub memory_load_percent: u32,
}

/// Advances CPU sampling state using `GetSystemTimes` counters and returns `[0.0, 100.0]`.
#[allow(
    clippy::cast_precision_loss,
    reason = "QPC deltas and CPU ticks fit cleanly within f64 signaling precision for rate ratios"
)]
#[must_use]
pub fn step_cpu_sample(
    state: &mut SystemMonitorState,
    now_qpc: i64,
    qpc_freq: i64,
    times: Option<(u64, u64, u64)>,
) -> f64 {
    let freq = qpc_freq.max(1) as f64;
    if state.last_cpu_qpc > 0 {
        let elapsed_ms = (now_qpc.saturating_sub(state.last_cpu_qpc) as f64) * 1000.0 / freq;
        if elapsed_ms < MIN_CPU_SAMPLE_MS {
            return state.smoothed_cpu.clamp(0.0, 100.0);
        }
    }

    let Some((idle, kernel, user)) = times else {
        return state.smoothed_cpu.clamp(0.0, 100.0);
    };

    if state.last_idle > 0 {
        let delta_idle = idle.saturating_sub(state.last_idle);
        let delta_kernel = kernel.saturating_sub(state.last_kernel);
        let delta_user = user.saturating_sub(state.last_user);
        let delta_total = delta_kernel.saturating_add(delta_user);
        if delta_total > 0 {
            let busy = delta_total.saturating_sub(delta_idle) as f64;
            let raw = (busy / (delta_total as f64) * 100.0).clamp(0.0, 100.0);
            state.smoothed_cpu = if state.has_cpu_measurement {
                state.smoothed_cpu * CPU_SMOOTHING + raw * (1.0 - CPU_SMOOTHING)
            } else {
                raw
            };
            state.has_cpu_measurement = true;
        }
    }

    state.last_idle = idle;
    state.last_kernel = kernel;
    state.last_user = user;
    state.last_cpu_qpc = now_qpc;
    state.smoothed_cpu.clamp(0.0, 100.0)
}

/// Advances network throughput state and returns `(down_bytes_per_sec, up_bytes_per_sec)`.
///
/// # Errors
/// Returns [`VnCoreError::Failure`] when `totals` is `None` (interface table query failed).
#[allow(
    clippy::cast_precision_loss,
    reason = "QPC deltas and byte deltas convert to f64 throughput rates matching C++"
)]
pub fn step_network_sample(
    state: &mut SystemMonitorState,
    now_qpc: i64,
    qpc_freq: i64,
    totals: Option<NetworkInterfaceTotals>,
) -> Result<(f64, f64), VnCoreError> {
    let freq = qpc_freq.max(1) as f64;
    let last = state.last_net_qpc;
    let elapsed = if last > 0 {
        (now_qpc.saturating_sub(last) as f64) / freq
    } else {
        0.0
    };
    if last > 0 && elapsed <= MIN_NET_SAMPLE_SECONDS {
        return Ok((state.down_bytes_per_sec, state.up_bytes_per_sec));
    }

    let Some(t) = totals else {
        state.down_bytes_per_sec = 0.0;
        state.up_bytes_per_sec = 0.0;
        return Err(VnCoreError::Failure(
            "network interface table query failed".to_owned(),
        ));
    };

    if !t.any_up {
        state.down_bytes_per_sec = 0.0;
        state.up_bytes_per_sec = 0.0;
        state.last_recv_bytes = 0;
        state.last_sent_bytes = 0;
        state.last_net_qpc = now_qpc;
        return Ok((0.0, 0.0));
    }

    if last > 0 {
        let delta_recv = t.received.saturating_sub(state.last_recv_bytes);
        let delta_sent = t.sent.saturating_sub(state.last_sent_bytes);
        state.down_bytes_per_sec = (delta_recv as f64) / elapsed;
        state.up_bytes_per_sec = (delta_sent as f64) / elapsed;
    }

    state.last_recv_bytes = t.received;
    state.last_sent_bytes = t.sent;
    state.last_net_qpc = now_qpc;
    Ok((state.down_bytes_per_sec, state.up_bytes_per_sec))
}

/// Normalizes memory status counters (`vn_sysmon_read_memory`).
#[must_use]
pub const fn normalize_memory_info(
    total_physical: u64,
    available_physical: u64,
    memory_load: u32,
    installed_kb: Option<u64>,
) -> SystemMemoryInfo {
    let installed_physical = match installed_kb {
        Some(kb) if kb > 0 => kb.saturating_mul(1024),
        _ => 0,
    };
    SystemMemoryInfo {
        total_physical,
        available_physical,
        installed_physical,
        memory_load_percent: if memory_load > 100 { 100 } else { memory_load },
    }
}

#[cfg(test)]
mod tests {
    use proptest::prelude::*;

    use super::*;

    #[test]
    fn cpu_sampling_preserves_smoothing_and_throttling() {
        let mut st = SystemMonitorState::default();
        let freq = 10_000_000;

        let cpu0 = step_cpu_sample(&mut st, 10_000_000, freq, Some((100, 200, 300)));
        assert!((cpu0 - 0.0).abs() < f64::EPSILON);

        let cpu_throttled = step_cpu_sample(&mut st, 10_200_000, freq, Some((200, 400, 600)));
        assert!((cpu_throttled - 0.0).abs() < f64::EPSILON);

        let cpu1 = step_cpu_sample(&mut st, 11_000_000, freq, Some((300, 700, 800)));
        assert!((cpu1 - 80.0).abs() < 1e-12);
    }

    #[test]
    fn network_and_memory_sampling_normalize_counters() {
        let mut st = SystemMonitorState::default();
        let freq = 10_000_000;
        let n0 = step_network_sample(
            &mut st,
            10_000_000,
            freq,
            Some(NetworkInterfaceTotals {
                received: 1000,
                sent: 500,
                any_up: true,
            }),
        )
        .unwrap();
        assert_eq!(n0, (0.0, 0.0));

        let n1 = step_network_sample(
            &mut st,
            20_000_000,
            freq,
            Some(NetworkInterfaceTotals {
                received: 3500,
                sent: 1500,
                any_up: true,
            }),
        )
        .unwrap();
        assert!((n1.0 - 2500.0).abs() < 1e-9);
        assert!((n1.1 - 1000.0).abs() < 1e-9);

        let mem = normalize_memory_info(16_000, 8_000, 150, Some(32));
        assert_eq!(mem.memory_load_percent, 100);
        assert_eq!(mem.installed_physical, 32_768);
    }

    fn miri_safe_proptest_config() -> ProptestConfig {
        #[cfg(miri)]
        {
            ProptestConfig {
                cases: 8,
                failure_persistence: None,
                ..ProptestConfig::default()
            }
        }
        #[cfg(not(miri))]
        {
            ProptestConfig::default()
        }
    }

    proptest! {
        #![proptest_config(miri_safe_proptest_config())]

        #[test]
        fn cpu_sample_is_always_clamped_to_0_100(
            idle0 in 1u64..10_000_000,
            kernel0 in 1u64..10_000_000,
            user0 in 1u64..10_000_000,
            d_idle in 0u64..1_000_000,
            d_kernel in 0u64..1_000_000,
            d_user in 0u64..1_000_000,
        ) {
            let mut st = SystemMonitorState::default();
            let _ = step_cpu_sample(&mut st, 1_000_000, 1_000_000, Some((idle0, kernel0, user0)));
            let pct = step_cpu_sample(
                &mut st,
                2_000_000,
                1_000_000,
                Some((idle0 + d_idle, kernel0 + d_kernel, user0 + d_user)),
            );
            prop_assert!(pct.is_finite() && (0.0..=100.0).contains(&pct));
        }
    }
}

/// Snapshot sample appended into [`SysmonHistoryRing`].
#[derive(Debug, Clone, Copy, Default, PartialEq)]
pub struct SysmonHistorySample {
    /// CPU usage percentage `[0.0, 100.0]`.
    pub cpu: f64,
    /// GPU usage percentage `[0.0, 100.0]`.
    pub gpu: f64,
    /// RAM usage percentage `[0.0, 100.0]`.
    pub ram_percent: f64,
    /// Network receive rate (bytes/sec).
    pub net_down_bps: f64,
    /// Network transmit rate (bytes/sec).
    pub net_up_bps: f64,
}

/// Zero-allocation fixed-capacity ring buffer for numeric telemetry samples.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct MetricRingBuffer {
    samples: [f64; SYSMON_HISTORY_CAPACITY],
    head: usize,
    len: usize,
}

impl Default for MetricRingBuffer {
    fn default() -> Self {
        Self::new()
    }
}

impl MetricRingBuffer {
    /// Creates an empty fixed-capacity telemetry ring buffer.
    #[must_use]
    pub const fn new() -> Self {
        Self {
            samples: [0.0; SYSMON_HISTORY_CAPACITY],
            head: 0,
            len: 0,
        }
    }

    /// Pushes a finite sample into the ring buffer, overwriting the oldest entry when full.
    pub fn push(&mut self, value: f64) {
        let sanitized = if value.is_finite() { value } else { 0.0 };
        self.samples[self.head] = sanitized;
        self.head = (self.head + 1) % SYSMON_HISTORY_CAPACITY;
        if self.len < SYSMON_HISTORY_CAPACITY {
            self.len += 1;
        }
    }

    /// Returns the number of stored samples (`<= SYSMON_HISTORY_CAPACITY`).
    #[must_use]
    pub const fn len(&self) -> usize {
        self.len
    }

    /// Returns true when no samples have been pushed.
    #[must_use]
    pub const fn is_empty(&self) -> bool {
        self.len == 0
    }

    /// Returns the most recently pushed value, or `0.0` if empty.
    #[must_use]
    pub fn latest(&self) -> f64 {
        if self.len == 0 {
            return 0.0;
        }
        let idx = if self.head == 0 {
            SYSMON_HISTORY_CAPACITY - 1
        } else {
            self.head - 1
        };
        self.samples[idx]
    }

    /// Clears all recorded samples without freeing or allocating memory.
    pub const fn clear(&mut self) {
        self.samples = [0.0; SYSMON_HISTORY_CAPACITY];
        self.head = 0;
        self.len = 0;
    }

    /// Copies up to `dst.len()` samples in chronological order (oldest first) and returns count copied.
    pub fn copy_ordered(&self, dst: &mut [f64]) -> usize {
        let count = self.len.min(dst.len());
        let start = if self.len < SYSMON_HISTORY_CAPACITY {
            self.len - count
        } else {
            (self.head + SYSMON_HISTORY_CAPACITY - count) % SYSMON_HISTORY_CAPACITY
        };
        for (i, slot) in dst.iter_mut().take(count).enumerate() {
            let idx = (start + i) % SYSMON_HISTORY_CAPACITY;
            *slot = self.samples[idx];
        }
        count
    }
}

/// Collection of fixed-capacity sparkline histories across primary system metrics.
#[derive(Debug, Clone, Copy, Default, PartialEq)]
pub struct SysmonHistoryRing {
    /// CPU utilization history (`0.0..=100.0`).
    pub cpu: MetricRingBuffer,
    /// GPU utilization history (`0.0..=100.0`).
    pub gpu: MetricRingBuffer,
    /// RAM utilization percent history (`0.0..=100.0`).
    pub ram: MetricRingBuffer,
    /// Network download throughput history (bytes/sec).
    pub net_down_bps: MetricRingBuffer,
    /// Network upload throughput history (bytes/sec).
    pub net_up_bps: MetricRingBuffer,
}

impl SysmonHistoryRing {
    /// Creates an empty collection of sparkline ring buffers.
    #[must_use]
    pub const fn new() -> Self {
        Self {
            cpu: MetricRingBuffer::new(),
            gpu: MetricRingBuffer::new(),
            ram: MetricRingBuffer::new(),
            net_down_bps: MetricRingBuffer::new(),
            net_up_bps: MetricRingBuffer::new(),
        }
    }

    /// Appends one telemetry tick across all tracked metric channels.
    pub fn record(&mut self, sample: SysmonHistorySample) {
        self.cpu.push(sample.cpu.clamp(0.0, 100.0));
        self.gpu.push(sample.gpu.clamp(0.0, 100.0));
        self.ram.push(sample.ram_percent.clamp(0.0, 100.0));
        self.net_down_bps.push(sample.net_down_bps.max(0.0));
        self.net_up_bps.push(sample.net_up_bps.max(0.0));
    }

    /// Resets all metric histories cleanly.
    pub const fn clear(&mut self) {
        self.cpu.clear();
        self.gpu.clear();
        self.ram.clear();
        self.net_down_bps.clear();
        self.net_up_bps.clear();
    }
}

/// Persistent byte-counter baseline for disk throughput differentiation.
#[derive(Debug, Clone, Copy, Default, PartialEq)]
pub struct DiskIoState {
    /// Previous cumulative read bytes.
    pub last_read_bytes: u64,
    /// Previous cumulative write bytes.
    pub last_write_bytes: u64,
    /// QPC timestamp of previous disk sample.
    pub last_qpc: i64,
    /// Most recent smoothed/computed read rate (bytes/sec).
    pub read_bytes_per_sec: f64,
    /// Most recent smoothed/computed write rate (bytes/sec).
    pub write_bytes_per_sec: f64,
}

/// Cumulative disk I/O counters at a single sample instant.
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct DiskIoTotals {
    /// Cumulative bytes read across physical/process counters.
    pub read_bytes: u64,
    /// Cumulative bytes written across physical/process counters.
    pub write_bytes: u64,
}

/// Differentiated disk read/write rates in bytes/sec.
#[derive(Debug, Clone, Copy, Default, PartialEq)]
pub struct DiskIoRates {
    /// Read throughput in bytes/second (`>= 0.0`).
    pub read_bytes_per_sec: f64,
    /// Write throughput in bytes/second (`>= 0.0`).
    pub write_bytes_per_sec: f64,
}

fn elapsed_qpc_seconds(last_qpc: i64, now_qpc: i64, frequency: i64) -> f64 {
    let delta_ticks = now_qpc.saturating_sub(last_qpc);
    #[allow(
        clippy::cast_precision_loss,
        reason = "QPC tick deltas and frequency fit cleanly within IEEE-754 mantissa"
    )]
    if delta_ticks > 0 && frequency > 0 {
        (delta_ticks as f64) / (frequency as f64)
    } else {
        0.0
    }
}

/// Differentiates cumulative disk I/O byte counters over elapsed QPC time.
pub fn step_disk_io_sample(
    state: &mut DiskIoState,
    now_qpc: i64,
    frequency: i64,
    totals: Option<DiskIoTotals>,
) -> DiskIoRates {
    let Some(t) = totals else {
        return DiskIoRates {
            read_bytes_per_sec: state.read_bytes_per_sec,
            write_bytes_per_sec: state.write_bytes_per_sec,
        };
    };

    if state.last_qpc == 0 || frequency <= 0 {
        state.last_read_bytes = t.read_bytes;
        state.last_write_bytes = t.write_bytes;
        state.last_qpc = now_qpc;
        state.read_bytes_per_sec = 0.0;
        state.write_bytes_per_sec = 0.0;
        return DiskIoRates::default();
    }

    let elapsed_secs = elapsed_qpc_seconds(state.last_qpc, now_qpc, frequency);
    if elapsed_secs >= MIN_DISK_SAMPLE_SECONDS {
        let dr = t.read_bytes.saturating_sub(state.last_read_bytes);
        let dw = t.write_bytes.saturating_sub(state.last_write_bytes);
        #[allow(
            clippy::cast_precision_loss,
            reason = "Single-interval disk byte deltas stay well below 2^53"
        )]
        {
            state.read_bytes_per_sec = (dr as f64) / elapsed_secs;
            state.write_bytes_per_sec = (dw as f64) / elapsed_secs;
        }
        state.last_read_bytes = t.read_bytes;
        state.last_write_bytes = t.write_bytes;
        state.last_qpc = now_qpc;
    }

    DiskIoRates {
        read_bytes_per_sec: state.read_bytes_per_sec,
        write_bytes_per_sec: state.write_bytes_per_sec,
    }
}

/// Normalized fixed-drive capacity metadata for Drive Capacity pills.
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct DriveSpaceSummary {
    /// Uppercase ASCII drive letter (e.g. `'C'`).
    pub drive_letter: char,
    /// Total drive size in bytes.
    pub total_bytes: u64,
    /// Free bytes available to caller.
    pub free_bytes: u64,
    /// Used percentage multiplied by 10 (`0..=1000`, e.g. `742` = `74.2%`).
    pub used_percent_tenths: u16,
}

/// Computes normalized drive usage summary without floating-point overflow.
#[must_use]
pub fn compute_drive_space_summary(
    drive_letter: char,
    total_bytes: u64,
    free_bytes: u64,
) -> DriveSpaceSummary {
    let clamped_free = free_bytes.min(total_bytes);
    let used = total_bytes.saturating_sub(clamped_free);
    let tenths = if total_bytes == 0 {
        0
    } else {
        let scaled = u128::from(used) * 1000 / u128::from(total_bytes);
        u16::try_from(scaled.min(1000)).unwrap_or(1000)
    };
    DriveSpaceSummary {
        drive_letter: drive_letter.to_ascii_uppercase(),
        total_bytes,
        free_bytes: clamped_free,
        used_percent_tenths: tenths,
    }
}

/// Snapshot entry representing a running process resource consumer.
#[derive(Debug, Clone, PartialEq)]
pub struct ProcessResourceConsumer {
    /// Windows process identifier (PID).
    pub pid: u32,
    /// Process image name (e.g. `chrome.exe`).
    pub name: String,
    /// Optional full executable path when inspectable without elevation.
    pub exe_path: String,
    /// Estimated CPU utilization percentage across total cores `[0.0, 100.0]`.
    pub cpu_percent: f64,
    /// Private/working set memory consumption in bytes.
    pub working_set_bytes: u64,
}

/// Normalizes OS thermal sensor readings (Celsius, Kelvin, or deci-Kelvin) into clamped `[10.0, 125.0]` °C.
#[must_use]
pub fn normalize_temperature_celsius(raw: f64) -> Option<f64> {
    if !raw.is_finite() {
        return None;
    }
    let celsius = if raw > 1800.0 {
        raw / 10.0 - 273.15
    } else if raw > 180.0 {
        raw - 273.15
    } else {
        raw
    };
    (celsius.is_finite() && (10.0..=125.0).contains(&celsius)).then_some(celsius)
}

/// Deterministically ranks and truncates process consumers by CPU%, then working set, then PID.
pub fn rank_top_processes(items: &mut Vec<ProcessResourceConsumer>, limit: usize) {
    for item in items.iter_mut() {
        item.cpu_percent = if item.cpu_percent.is_finite() {
            item.cpu_percent.clamp(0.0, 100.0)
        } else {
            0.0
        };
    }
    items.sort_by(|a, b| {
        b.cpu_percent
            .total_cmp(&a.cpu_percent)
            .then_with(|| b.working_set_bytes.cmp(&a.working_set_bytes))
            .then_with(|| a.pid.cmp(&b.pid))
    });
    items.truncate(limit);
}

#[cfg(test)]
mod extension_tests {
    use super::*;

    #[test]
    fn metric_ring_buffer_wraps_and_preserves_order() {
        let mut ring = MetricRingBuffer::new();
        assert!(ring.is_empty());
        assert!((ring.latest() - 0.0).abs() < f64::EPSILON);

        for i in 0..75 {
            ring.push(f64::from(i));
        }
        assert_eq!(ring.len(), SYSMON_HISTORY_CAPACITY);
        assert!((ring.latest() - 74.0).abs() < f64::EPSILON);

        let mut out = [0.0; SYSMON_HISTORY_CAPACITY];
        let n = ring.copy_ordered(&mut out);
        assert_eq!(n, SYSMON_HISTORY_CAPACITY);
        assert!((out[0] - 15.0).abs() < f64::EPSILON);
        assert!((out[SYSMON_HISTORY_CAPACITY - 1] - 74.0).abs() < f64::EPSILON);

        ring.push(f64::NAN);
        assert!((ring.latest() - 0.0).abs() < f64::EPSILON);
    }

    #[test]
    fn disk_io_differentiates_safely() {
        let mut state = DiskIoState::default();
        let initial = step_disk_io_sample(
            &mut state,
            10_000_000,
            10_000_000,
            Some(DiskIoTotals {
                read_bytes: 1_000,
                write_bytes: 2_000,
            }),
        );
        assert!((initial.read_bytes_per_sec - 0.0).abs() < f64::EPSILON);

        let next = step_disk_io_sample(
            &mut state,
            20_000_000,
            10_000_000,
            Some(DiskIoTotals {
                read_bytes: 501_000,
                write_bytes: 202_000,
            }),
        );
        assert!((next.read_bytes_per_sec - 500_000.0).abs() < 1e-6);
        assert!((next.write_bytes_per_sec - 200_000.0).abs() < 1e-6);
    }

    #[test]
    fn drive_space_and_process_ranking_work() {
        let d = compute_drive_space_summary('c', 1_000_000, 250_000);
        assert_eq!(d.drive_letter, 'C');
        assert_eq!(d.used_percent_tenths, 750);

        let mut list = vec![
            ProcessResourceConsumer {
                pid: 20,
                name: "a.exe".to_owned(),
                exe_path: String::new(),
                cpu_percent: 4.5,
                working_set_bytes: 100,
            },
            ProcessResourceConsumer {
                pid: 10,
                name: "b.exe".to_owned(),
                exe_path: String::new(),
                cpu_percent: 4.5,
                working_set_bytes: 500,
            },
            ProcessResourceConsumer {
                pid: 30,
                name: "c.exe".to_owned(),
                exe_path: String::new(),
                cpu_percent: 25.0,
                working_set_bytes: 50,
            },
        ];
        rank_top_processes(&mut list, 2);
        assert_eq!(list.len(), 2);
        assert_eq!(list[0].pid, 30);
        assert_eq!(list[1].pid, 10);
    }

    #[test]
    fn temperature_normalization_handles_kelvin_deci_kelvin_and_celsius() {
        assert!((normalize_temperature_celsius(52.5).unwrap() - 52.5).abs() < 1e-6);
        assert!((normalize_temperature_celsius(325.15).unwrap() - 52.0).abs() < 1e-6);
        assert!((normalize_temperature_celsius(3251.5).unwrap() - 52.0).abs() < 1e-6);
        assert!(normalize_temperature_celsius(0.0).is_none());
        assert!(normalize_temperature_celsius(f64::NAN).is_none());
    }
}
