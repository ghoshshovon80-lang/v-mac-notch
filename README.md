<div align="center">

# V Mac Notch

**A sleek, hardware-accelerated Dynamic Island & macOS-style Notch control hub for Windows 10 & Windows 11.**

Built with **.NET 10 (WPF)** and a custom **Rust native engine (`vnotch_rust.dll`)** for low-overhead real-time hardware telemetry, fluid animations, instant file storage, clipboard history, and universal media control at the top of your screen.

[![GitHub Repository](https://img.shields.io/badge/GitHub-v--mac--notch-181717?style=for-the-badge&logo=github)](https://github.com/ghoshshovon80-lang/v-mac-notch)
[![Join Discord](https://img.shields.io/badge/Discord-Join%20Server-5865F2?style=for-the-badge&logo=discord&logoColor=white)](https://discord.gg/KW2n6pPSf)
[![Facebook](https://img.shields.io/badge/Facebook-Connect-1877F2?style=for-the-badge&logo=facebook&logoColor=white)](https://www.facebook.com/share/1A2nXjcFwF/)

</div>

---

## Visual Overview

### Idle / Minimized Hardware Telemetry Pill
When no media is playing, the default collapsed notch pill stays visible at the top of your display showing live **Battery Percentage** (with charging/AC status), **CPU Temperature (°C)**, and **GPU Temperature (°C)** side-by-side with crisp vector icons and automatic dynamic width sizing:

<div align="center">
  <img src="Assets/readme/idle-hardware-pill.png" alt="V Mac Notch Idle Hardware Telemetry Pill showing Battery Percentage, CPU Temperature, and GPU Temperature" />
</div>

### Expanded Control Hub (Media, File Shelf, Clipboard History & Telemetry)
Hover or click the notch pill to expand media playback controls, your quick-access **Clipboard History (`CLIP`)**, drag-and-drop **File Shelf (`SHELF`)**, calendar widget, and hardware telemetry strip:

<div align="center">
  <img src="Assets/readme/expanded-notch-hub.png" alt="V Mac Notch Expanded Hub showing Media Controls, CLIP preview, SHELF file drop zone, Calendar, and Telemetry" />
</div>

---

## Key Features

### 1. Idle & Expanded Hardware Monitoring
- **Minimized Notch Telemetry (`CollapsedHardwarePanel`)**: Displays live **Battery Percentage** (with adaptive battery bar icon), **CPU Temperature (°C)** (microchip icon), and **GPU Temperature (°C)** (thermometer icon) with cool/warm/hot thermal color states.
- **Auto-Fitting Dynamic Pill Width**: Automatically measures telemetry content and widens the collapsed pill cleanly when needed so icons and temperature readings never clip or overlap.
- **On-Demand Native Sampling**: Powered by PDH Thermal Zone queries and DXGI/`D3DKMT` GPU adapter telemetry in `vnotch_rust.dll`, active only when telemetry surfaces are visible.
- **System Monitor Popup**: Click the telemetry strip to open detailed CPU/GPU/Disk sparklines, memory usage, network speeds, drive capacity pills, and top resource consumers.

### 2. Media Playback Controls & Live Activity
- **Universal Media Session Control**: Play/Pause, Next, Previous, interactive seek bar, scrolling track title marquee, artwork display, and per-app audio mixer integration.
- **Seamless State Transition**: Automatically switches between the compact music visualizer pill while media is playing and the hardware telemetry pill when idle.
- **Focus Live Activity Pill**: Built-in Pomodoro focus and break timer pill accessible from the notch.

### 3. File Shelf & Quick-Access Clipboard History
- **Drag-and-Drop File Shelf (`SHELF`)**: Drag files onto the notch pill or directly onto the `SHELF` pill in the expanded view for temporary staging, previews, and ZIP archive bundling.
- **Quick-Access Clipboard History (`CLIP`)**: Shows a live snippet of your most recent clipboard entry; click to open the categorized tray (`All`, `Files`, `Pin`, `Code`, `Links`, `Images`, `Colors`, `Personal`).
- **Color Eyedropper & Lock HUD**: Built-in screen color loupe and translucent on-screen Caps Lock / Num Lock / Scroll Lock indicators.

### 4. Rebranding & Open Link Configuration
- Fully rebranded across window titles, tray tooltip, Settings/About UI, localization bundles (17 languages), application manifests, and installer configuration as **V Mac Notch**.
- All repository and community URLs are centralized cleanly inside [`Services/AppLinks.cs`](Services/AppLinks.cs) so destinations can be inspected or customized in one place.

---

## System Requirements

| Component | Requirement |
| --- | --- |
| **Operating System** | Windows 10 (build 19041+) or Windows 11 (`x64`) |
| **Desktop Runtime (Running Prebuilt Binary)** | [.NET 10 Desktop Runtime (win-x64)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) |
| **Toolchain (Building from Source)** | .NET 10 SDK, Rust toolchain (`cargo`), Visual Studio 2022 MSVC Build Tools |

---

## Installation & Usage

### Quick Start (Prebuilt Release)
1. Download the latest release files from **[https://github.com/ghoshshovon80-lang/v-mac-notch](https://github.com/ghoshshovon80-lang/v-mac-notch)** (`V-Notch.exe` and `vnotch_rust.dll` must stay in the same directory).
2. Double-click **`V-Notch.exe`** (or the **`V Mac Notch`** Desktop shortcut).
3. In its default idle state, the minimized pill at the top-center of your screen displays **Battery %**, **CPU °C**, and **GPU °C** in real time.
4. **Hover or click** the pill to expand **Media Playback Controls**, **Quick-Access Clipboard (`CLIP`)**, **File Shelf (`SHELF`)**, and calendar controls.
5. **Drag and drop** files onto the notch pill or `SHELF` pill to store them in the temporary File Shelf.
6. **Right-click the System Tray icon** to expand/collapse the notch, open **V Mac Notch Settings**, or toggle **Start with Windows**.

### Building from Source

```powershell
# 1. Clone the repository
git clone https://github.com/ghoshshovon80-lang/v-mac-notch.git
cd v-mac-notch

# 2. Build the native Rust engine (from a VS Build Tools / Developer Prompt)
cargo build --manifest-path rust/Cargo.toml --release

# 3. Publish the Release .NET 10 WPF executable alongside vnotch_rust.dll
dotnet publish V-Notch.csproj -c Release -r win-x64 -o publish_out
```

Run verification suites:

```powershell
cargo clippy --manifest-path rust/Cargo.toml --workspace --all-targets
dotnet test Tests/VNotch.Tests.csproj -c Release
```

---

## Links & Community

| Platform | URL |
| --- | --- |
| **GitHub Repository** | [https://github.com/ghoshshovon80-lang/v-mac-notch](https://github.com/ghoshshovon80-lang/v-mac-notch) |
| **Git Clone URL** | `https://github.com/ghoshshovon80-lang/v-mac-notch.git` |
| **Discord Community** | [https://discord.gg/KW2n6pPSf](https://discord.gg/KW2n6pPSf) |
| **Facebook Profile** | [https://www.facebook.com/share/1A2nXjcFwF/](https://www.facebook.com/share/1A2nXjcFwF/) |

---

## License

Open-source under the **Apache License 2.0**. See [LICENSE](LICENSE) for details.
