<div align="center">

# V Mac Notch

**A sleek, hardware-accelerated Dynamic Island & macOS-inspired Notch overlay for Windows 10 & Windows 11.**

Built with **.NET 10 (WPF)** and a high-performance **Rust native engine (`vnotch_rust.dll`)** for low-overhead hardware telemetry, smooth physics animations, and instant productivity access right at the top of your screen.

[![GitHub Repository](https://img.shields.io/badge/GitHub-v--mac--notch-181717?style=for-the-badge&logo=github)](https://github.com/ghoshshovon80-lang/v-mac-notch)
[![Join Discord](https://img.shields.io/badge/Discord-Join%20Server-5865F2?style=for-the-badge&logo=discord&logoColor=white)](https://discord.gg/KW2n6pPSf)
[![Facebook](https://img.shields.io/badge/Facebook-Connect-1877F2?style=for-the-badge&logo=facebook&logoColor=white)](https://www.facebook.com/share/1A2nXjcFwF/)

</div>

---

## Overview

**V Mac Notch** transforms the top edge of your Windows display into an interactive, Liquid-Glass control hub. Hover or click the pill to expand real-time hardware telemetry, media playback controls, drag-and-drop temporary file storage, and searchable clipboard history without breaking your workflow.

---

## Key Features

### Real-Time Hardware Monitoring (Idle Collapsed Pill & Expanded HUD)
- **Idle / Minimized Notch Pill Telemetry**: When no media is playing, the default collapsed notch pill displays live **Battery Percentage** (with dynamic Battery level icon), **CPU Temperature (°C)** (with CPU microchip icon), and **GPU Temperature (°C)** (with thermometer icon) side-by-side with adaptive cool/warm/hot color states.
- **Auto-Fitting Dynamic Pill Width**: The collapsed notch smoothly widens automatically when needed so hardware icons and temperatures never clip or overlap, and transitions seamlessly when media starts playing.
- **Expanded Telemetry & Popup**: Also surfaces live readings in the expanded notch view and detailed **System Monitor Popup** (CPU/GPU/Disk sparklines, RAM usage, network throughput, drives, and top processes), backed by low-overhead Rust `PDH Thermal Zone` + `D3DKMT` adapter queries whenever the pill is visible.

### Media Playback Controls & Live Activity
- **Universal Media Session Controls**: Play/Pause, Next, Previous, interactive seek bar, scrolling track marquee, and album artwork directly in the expanded notch view.
- **Volume & Output Control**: Smooth inline volume adjustment synced with active Windows audio sessions.
- **Focus Live Activity Pill**: Built-in Pomodoro focus & break countdown pill visible even when collapsed.

### Quick-Access File Shelf & Clipboard History
- **Drag-and-Drop File Shelf**: Drop files onto the notch pill or directly onto the **File Shelf (`SHELF`)** quick-access pill in the expanded notch to store temporary files and bundle paths into ZIP archives.
- **Quick-Access Clipboard History (`CLIP`)**: Instant preview of your latest copied item in the expanded notch; one click opens the categorized Clipboard Tray (`All`, `Files`, `Pin`, `Code`, `Links`, `Images`, `Colors`, `Personal`).
- **Color Eyedropper & Lock Key HUD**: Built-in screen color picker loupe and translucent Caps Lock / Num Lock / Scroll Lock on-screen notifications.

### Native Windows Integration
- **Start with Windows**: Toggle automatic launch at login directly from the system tray menu or Settings window.
- **17 Languages**: Localized UI across 17 languages with RTL support and hardware-accelerated Direct2D rendering.

---

## System Requirements

| Requirement | Specification |
| --- | --- |
| **Operating System** | Windows 10 (build 19041+) or Windows 11 (64-bit / `win-x64`) |
| **Runtime (Framework-Dependent Build)** | [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) |
| **Build Tools (Building from Source)** | .NET 10 SDK, Rust toolchain (`cargo` + MSVC Build Tools) |

---

## Installation & Usage

### Option 1: Prebuilt Release
1. Download the latest release build from the **[GitHub Releases](https://github.com/ghoshshovon80-lang/v-mac-notch/releases)** page.
2. Ensure `V-Notch.exe` and `vnotch_rust.dll` remain in the same folder.
3. Launch **`V-Notch.exe`** — the **V Mac Notch** pill appears centered at the top of your primary monitor.
4. **Right-click the System Tray icon** to expand/hide the notch, open **V Mac Notch Settings**, or toggle **Start with Windows**.

### Option 2: Building from Source

```powershell
# 1. Clone the repository
git clone https://github.com/ghoshshovon80-lang/v-mac-notch.git
cd v-mac-notch

# 2. Build the native Rust engine (vnotch_rust.dll)
# Run from a Developer Command Prompt / VS Build Tools environment:
cargo build --manifest-path rust/Cargo.toml --release

# 3. Publish the .NET 10 WPF release binary (win-x64)
dotnet publish V-Notch.csproj -c Release -r win-x64
```

To run the full automated Rust & .NET verification suite:

```powershell
cargo clippy --manifest-path rust/Cargo.toml --workspace --all-targets
cargo test --manifest-path rust/Cargo.toml --workspace
dotnet test Tests/VNotch.Tests.csproj -c Release
```

---

## Community, Source & Links

| Channel | Link |
| --- | --- |
| **GitHub Repository** | [https://github.com/ghoshshovon80-lang/v-mac-notch](https://github.com/ghoshshovon80-lang/v-mac-notch) |
| **Discord Community** | [https://discord.gg/KW2n6pPSf](https://discord.gg/KW2n6pPSf) |
| **Facebook Profile** | [https://www.facebook.com/share/1A2nXjcFwF/](https://www.facebook.com/share/1A2nXjcFwF/) |
| **Bug Reports & Source** | [GitHub Issues & Repository](https://github.com/ghoshshovon80-lang/v-mac-notch) |

---

## License

This project is open source and licensed under the **Apache License 2.0**. See [LICENSE](LICENSE) for full license terms.
