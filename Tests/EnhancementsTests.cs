using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Microsoft.Extensions.DependencyInjection;
using VNotch.Controllers;
using VNotch.Controls;
using VNotch.Interop;
using VNotch.Models;
using VNotch.Modules;
using VNotch.Services;
using VNotch.Services.Clipboard;
using VNotch.ViewModels;
using VNotch.Tests.Fakes;
using Xunit;

namespace VNotch.Tests;

public sealed class EnhancementsTests
{
    [Fact]
    public void FocusLiveActivityTracker_CyclesPomodoroAndTracksProgress()
    {
        var tracker = new FocusLiveActivityTracker { AutoStartWhiteNoise = true };
        Assert.False(tracker.IsActive);

        tracker.StartSession(TimeSpan.FromMinutes(25), FocusLivePhase.Focus);
        tracker.UpdateRemaining(TimeSpan.FromMinutes(12.5));
        FocusLiveActivitySnapshot mid = tracker.Snapshot();
        Assert.True(mid.IsActive);
        Assert.Equal("FOCUS", mid.PhaseBadge);
        Assert.Equal("12:30", mid.FormattedRemaining);
        Assert.InRange(mid.ProgressFraction, 0.49, 0.51);
        Assert.True(mid.AutoWhiteNoiseEnabled);

        for (int i = 0; i < 3; i++)
        {
            FocusLivePhase next = tracker.NotifyCompleted(out TimeSpan suggested);
            Assert.Equal(FocusLivePhase.ShortBreak, next);
            Assert.Equal(TimeSpan.FromMinutes(FocusLiveActivityTracker.DefaultShortBreakMinutes), suggested);
            tracker.StartSession(TimeSpan.FromMinutes(25), FocusLivePhase.Focus);
        }

        FocusLivePhase fourthBreak = tracker.NotifyCompleted(out TimeSpan longBreak);
        Assert.Equal(FocusLivePhase.LongBreak, fourthBreak);
        Assert.Equal(TimeSpan.FromMinutes(FocusLiveActivityTracker.DefaultLongBreakMinutes), longBreak);
        Assert.Equal(4, tracker.CompletedFocusCycles);

        tracker.Reset();
        Assert.False(tracker.IsActive);
    }

    [Fact]
    public void SystemMonitorSessionV3_SamplesTelemetryAndHistoryRing()
    {
        using var session = SystemMonitorSessionSafeHandle.Create();
        VnSystemTelemetryV3 sample = session.Sample();
        Assert.InRange(sample.CpuPercent, 0.0, 100.0);
        Assert.InRange(sample.GpuPercent, 0.0, 100.0);
        Assert.True(double.IsNaN(sample.CpuTempCelsius) || sample.CpuTempCelsius is > 0.0 and < 150.0);
        Assert.True(double.IsNaN(sample.GpuTempCelsius) || sample.GpuTempCelsius is > 0.0 and < 150.0);
        Assert.True(sample.RamTotalBytes > 0);
        Assert.Equal(1u, sample.HistoryLen);

        Span<double> buf = stackalloc double[SystemMonitorSessionSafeHandle.HistoryCapacity];
        int written = session.ReadHistory(SysmonHistoryMetric.Cpu, buf);
        Assert.Equal(1, written);

        SysmonDetailsPayloadDto details = session.SampleDetails(includeProcesses: true, topLimit: 5);
        Assert.NotEmpty(details.Drives);
        Assert.NotEmpty(details.Processes);
    }

    [Fact]
    public void FileShelfArchiveHelper_CompressesFilesIntoValidZip()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"vnotch_zip_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            string fileA = Path.Combine(tempRoot, "alpha.txt");
            string fileB = Path.Combine(tempRoot, "beta.txt");
            File.WriteAllText(fileA, "Hello V-Notch archive!");
            File.WriteAllText(fileB, "Compressed via vnotch_rust.dll");
            string zipOut = Path.Combine(tempRoot, "bundle.zip");

            FileShelfArchiveResult result = FileShelfArchiveHelper.CompressPathsToZip([fileA, fileB], zipOut);
            Assert.Equal(zipOut, result.ArchivePath);
            Assert.Equal(2, result.InputPathCount);
            Assert.True(File.Exists(zipOut));
            Assert.True(result.ArchiveFileBytes > 0);

            using ZipArchive archive = ZipFile.OpenRead(zipOut);
            Assert.Equal(2, archive.Entries.Count);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ActionBorder_ClickHandlers_MatchExactMouseButtonEventArgsSignature()
    {
        string repoRoot = FindRepoRoot();
        Assembly appAssembly = typeof(MainWindow).Assembly;
        XNamespace xamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";
        const BindingFlags HandlerFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        int verifiedHandlers = 0;
        foreach (string xamlFile in Directory.EnumerateFiles(repoRoot, "*.xaml", SearchOption.AllDirectories))
        {
            if (xamlFile.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                xamlFile.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            XDocument doc = XDocument.Load(xamlFile);
            string? xClass = (string?)doc.Root?.Attribute(xamlNs + "Class");
            if (string.IsNullOrWhiteSpace(xClass))
            {
                continue;
            }

            Type? codeBehindType = appAssembly.GetType(xClass);
            Assert.NotNull(codeBehindType);

            foreach (XElement elem in doc.Descendants().Where(static e => e.Name.LocalName == "ActionBorder"))
            {
                string? handlerName = (string?)elem.Attribute("Click");
                if (string.IsNullOrWhiteSpace(handlerName))
                {
                    continue;
                }

                MethodInfo? method = codeBehindType!.GetMethod(handlerName, HandlerFlags);
                Assert.True(method is not null, $"{xClass}.{handlerName} referenced in {Path.GetFileName(xamlFile)} was not found.");
                ParameterInfo[] parameters = method!.GetParameters();
                Assert.Equal(2, parameters.Length);
                Assert.Equal(typeof(object), parameters[0].ParameterType);
                Assert.True(
                    parameters[1].ParameterType == typeof(MouseButtonEventArgs),
                    $"{xClass}.{handlerName} must accept MouseButtonEventArgs for ActionBorder.Click BAML binding, got {parameters[1].ParameterType.Name}.");
                verifiedHandlers++;
            }
        }

        Assert.True(verifiedHandlers >= 20, $"Expected ActionBorder Click handlers, verified only {verifiedHandlers}.");
    }

    [Fact]
    public void TrayMenu_IncludesStartWithWindowsToggle_AndMainWindowAcceptsSettingsAppService()
    {
        string repoRoot = FindRepoRoot();
        XDocument mainXaml = XDocument.Load(Path.Combine(repoRoot, "Windows", "MainWindow.xaml"));
        XNamespace xamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        XElement? menuAutoStart = mainXaml.Descendants()
            .SingleOrDefault(e => (string?)e.Attribute(xamlNs + "Name") == "MenuAutoStart");
        Assert.NotNull(menuAutoStart);
        Assert.Equal("True", (string?)menuAutoStart!.Attribute("IsCheckable"));
        Assert.Equal("ToggleAutoStart_Click", (string?)menuAutoStart.Attribute("Click"));

        XDocument settingsXaml = XDocument.Load(Path.Combine(repoRoot, "Windows", "SettingsWindow.xaml"));
        XElement? autoStartCheck = settingsXaml.Descendants()
            .SingleOrDefault(e => (string?)e.Attribute(xamlNs + "Name") == "AutoStartCheck");
        Assert.NotNull(autoStartCheck);
        Assert.Equal("AutoStartCheck_Changed", (string?)autoStartCheck!.Attribute("Checked"));
        Assert.Equal("AutoStartCheck_Changed", (string?)autoStartCheck.Attribute("Unchecked"));

        // Core and Application layers remain completely decoupled from WPF UI.
        foreach (Assembly coreAsm in new[] { typeof(VNotch.Contracts.INotchModule).Assembly, typeof(VNotch.ApplicationServices.ChatSession).Assembly })
        {
            Assert.DoesNotContain(coreAsm.GetReferencedAssemblies(), a =>
                a.Name is "PresentationFramework" or "PresentationCore" or "WindowsBase" or "V-Notch");
        }
    }

    [Fact]
    public void ControlsAndMainWindow_InstantiateWithoutBamlErrors_AndStartupToggleWorks()
    {
        Exception? failure = null;

        void ExecuteOnSta()
        {
            try
            {
                BackgroundTestWindows.EnsureApplicationResources();

                var settingsService = new FakeSettingsService(new NotchSettings
                {
                    EnableSpotlight = false,
                    AutoCheckUpdates = false,
                    EnableWeather = false,
                    AutoStart = true
                });
                var startupManager = new StubStartupManager(false);
                var settingsAppService = new SettingsApplicationService(settingsService, startupManager);

                var detailsPanel = new SystemMonitorDetailsPanel(() => { });
                Assert.NotNull(detailsPanel);
                detailsPanel.UpdateTelemetry(
                    new SystemMonitorInfo
                    {
                        CpuPercent = 42.0,
                        GpuPercent = 31.0,
                        CpuTempCelsius = 58.2,
                        GpuTempCelsius = 71.6,
                        RamUsedBytes = 4UL * 1024 * 1024 * 1024,
                        RamTotalBytes = 16UL * 1024 * 1024 * 1024,
                    },
                    [42.0],
                    [31.0],
                    null);
                Assert.Contains("58°C", detailsPanel.CpuDetailValue.Text);
                Assert.Contains("72°C", detailsPanel.GpuDiskDetailValue.Text);

                var loupe = new EyedropperLoupeWindow(_ => { });
                loupe.Close();

                string tempClipboardRoot = Path.Combine(Path.GetTempPath(), $"vnotch_clipboard_test_{Guid.NewGuid():N}");
                Directory.CreateDirectory(tempClipboardRoot);
                try
                {
                    var services = new ServiceCollection();
                    ServiceConfigurator.ConfigureServices(services);
                    services.AddSingleton<ISettingsService>(settingsService);
                    services.AddSingleton<IStartupManager>(startupManager);
                    services.AddSingleton<ISettingsApplicationService>(settingsAppService);
                    services.AddSingleton<IMediaDetectionService>(new FakeMediaDetectionService());
                    services.AddSingleton<IDispatcherService>(new FakeDispatcherService());
                    services.AddSingleton<ISpotlightController>(new NoOpSpotlightController());
                    using ServiceProvider provider = services.BuildServiceProvider();

                    var clipboardStore = new ClipboardHistoryStore(tempClipboardRoot);
                    try
                    {
                        var mainWindow = new MainWindow(
                            settingsService,
                            provider.GetRequiredService<IMediaDetectionService>(),
                            provider.GetRequiredService<ShellViewModel>(),
                            provider.GetRequiredService<IUpdateService>(),
                            provider.GetRequiredService<IModuleLifecycleManager>(),
                            provider.GetRequiredService<BatteryModule>(),
                            provider.GetRequiredService<CalendarModule>(),
                            provider.GetRequiredService<BluetoothModule>(),
                            provider.GetRequiredService<PrivacyIndicatorModule>(),
                            provider.GetRequiredService<WeatherModule>(),
                            provider.GetRequiredService<SystemMonitorModule>(),
                            provider.GetRequiredService<ISpotlightController>(),
                            provider.GetRequiredService<NotchTransitionCoordinator>(),
                            clipboardStore,
                            provider.GetRequiredService<Func<AudioMixerService>>(),
                            provider.GetRequiredService<Func<IVolumeService>>(),
                            settingsAppService);
                        try
                        {
                            Assert.Equal("V Mac Notch", mainWindow.Title);
                            Assert.NotNull(mainWindow.FocusLiveActivityPill);
                            Assert.NotNull(mainWindow.CollapsedHardwarePanel);
                            Assert.NotNull(mainWindow.CollapsedBatteryText);
                            Assert.NotNull(mainWindow.CollapsedCpuTempText);
                            Assert.NotNull(mainWindow.CollapsedGpuTempText);
                            Assert.NotNull(mainWindow.MainHardwareTelemetryStrip);
                            Assert.NotNull(mainWindow.QuickClipboardPill);
                            Assert.NotNull(mainWindow.QuickFileShelfPill);
                            Assert.NotNull(mainWindow.MediaPlayback);
                            Assert.NotNull(mainWindow.MenuAutoStart);
                            Assert.False(mainWindow.MenuAutoStart.IsChecked);

                            mainWindow.UpdateMainHardwareTelemetry(
                                new SystemMonitorInfo { CpuTempCelsius = 58.2, GpuTempCelsius = 71.6 },
                                new BatteryInfo { HasBattery = true, Percentage = 84, IsCharging = true });
                            Assert.Equal("⚡ 84%", mainWindow.HardwareBatteryText.Text);
                            Assert.Equal("C 58°", mainWindow.HardwareCpuTempText.Text);
                            Assert.Equal("G 72°", mainWindow.HardwareGpuTempText.Text);
                            Assert.Equal("⚡ 84%", mainWindow.CollapsedBatteryText.Text);
                            Assert.Equal("CPU 58°C", mainWindow.CollapsedCpuTempText.Text);
                            Assert.Equal("GPU 72°C", mainWindow.CollapsedGpuTempText.Text);

                            double collapsedWidth = (double)typeof(MainWindow)
                                .GetMethod("GetCollapsedWidth", BindingFlags.Instance | BindingFlags.NonPublic)!
                                .Invoke(mainWindow, null)!;
                            Assert.True(collapsedWidth >= 190.0, $"Expected collapsed notch width to accommodate hardware icons without clipping, got {collapsedWidth}.");

                            mainWindow.UpdateMainHardwareTelemetry(
                                new SystemMonitorInfo { CpuTempCelsius = double.NaN, GpuTempCelsius = double.NaN },
                                new BatteryInfo { HasBattery = false });
                            Assert.Equal("AC", mainWindow.HardwareBatteryText.Text);
                            Assert.Equal("C --°", mainWindow.HardwareCpuTempText.Text);
                            Assert.Equal("G --°", mainWindow.HardwareGpuTempText.Text);
                            Assert.Equal("AC", mainWindow.CollapsedBatteryText.Text);
                            Assert.Equal("CPU --°C", mainWindow.CollapsedCpuTempText.Text);
                            Assert.Equal("GPU --°C", mainWindow.CollapsedGpuTempText.Text);

                            var toggleTask = (Task)typeof(MainWindow).GetMethod("ToggleAutoStartAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                                .Invoke(mainWindow, null)!;
                            toggleTask.GetAwaiter().GetResult();

                            Assert.True(startupManager.Enabled);
                            Assert.True(settingsService.Load().AutoStart);
                            Assert.True(mainWindow.MenuAutoStart.IsChecked);
                        }
                        finally
                        {
                            mainWindow.Close();
                        }
                    }
                    finally
                    {
                        clipboardStore.DisposeAsync().AsTask().GetAwaiter().GetResult();
                    }
                }
                finally
                {
                    try { Directory.Delete(tempClipboardRoot, recursive: true); } catch { }
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        }

        if (Application.Current is { Dispatcher: { } existingDispatcher })
        {
            existingDispatcher.Invoke(ExecuteOnSta);
        }
        else
        {
            var sta = new Thread(ExecuteOnSta);
            sta.SetApartmentState(ApartmentState.STA);
            sta.Start();
            Assert.True(sta.Join(TimeSpan.FromSeconds(30)), "Timed out instantiating WPF views on STA thread.");
        }

        if (failure != null)
        {
            throw new Exception("WPF BAML/startup verification failed.", failure);
        }
    }

    [Fact]
    public void RebrandingAndSocialLinks_AreStrictlyUpdatedAndFreeOfLegacyUrls()
    {
        Assert.Equal("https://github.com/ghoshshovon80-lang/v-mac-notch", AppLinks.GitHubRepositoryUrl);
        Assert.Equal("https://github.com/ghoshshovon80-lang/v-mac-notch.git", AppLinks.GitHubCloneUrl);
        Assert.Equal("https://github.com/ghoshshovon80-lang/v-mac-notch/releases", AppLinks.GitHubReleasesUrl);
        Assert.Equal("https://discord.gg/KW2n6pPSf", AppLinks.DiscordInviteUrl);
        Assert.Equal("https://www.facebook.com/share/1A2nXjcFwF/", AppLinks.FacebookProfileUrl);

        Assert.Equal(AppLinks.GitHubReleasesUrl, AppIntegrityService.OfficialReleasesUrl);
        Assert.StartsWith("V-Mac-Notch/", AppVersion.UserAgent, StringComparison.Ordinal);
        Assert.Contains(AppLinks.GitHubRepositoryUrl, AppVersion.UserAgent, StringComparison.Ordinal);

        string repoRoot = FindRepoRoot();
        string[] legacyTokens = ["w0otdev", "rain.107", "rainaku", "GqdpQNyHd", "v-notch.vercel.app", "PhuocLe678"];
        string[] checkedFiles =
        [
            "Services/AppLinks.cs",
            "Windows/MainWindow.xaml",
            "Windows/SettingsWindow.xaml",
            "Windows/SettingsWindow.Actions.cs",
            "Windows/SettingsWindow.Controls.cs",
            "Windows/SettingsWindow.AiUsage.cs",
            "Setup/TermsOfServicePage.cs",
            "Locales/en.json",
            "Package.appxmanifest",
            "V-Notch.csproj",
        ];

        foreach (string rel in checkedFiles)
        {
            string content = File.ReadAllText(Path.Combine(repoRoot, rel));
            foreach (string legacy in legacyTokens)
            {
                Assert.DoesNotContain(legacy, content, StringComparison.OrdinalIgnoreCase);
            }
        }

        string actions = File.ReadAllText(Path.Combine(repoRoot, "Windows/SettingsWindow.Actions.cs"));
        string controls = File.ReadAllText(Path.Combine(repoRoot, "Windows/SettingsWindow.Controls.cs"));
        Assert.Contains("AppLinks.GitHubRepositoryUrl", actions, StringComparison.Ordinal);
        Assert.DoesNotContain("issues/new", actions, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("discussions", actions, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("AppLinks.DiscordInviteUrl", controls, StringComparison.Ordinal);
        Assert.Contains("DiscordInviteUrl", actions, StringComparison.Ordinal);
        Assert.Contains("AppLinks.FacebookProfileUrl", actions, StringComparison.Ordinal);

        var launched = new System.Collections.Generic.List<string>();
        var previousOverride = SafeLauncher.ExternalLinkOverride;
        try
        {
            SafeLauncher.ExternalLinkOverride = url => { launched.Add(url); return true; };
            Assert.True(SafeLauncher.TryOpenExternalLink(AppLinks.GitHubRepositoryUrl));
            Assert.True(SafeLauncher.TryOpenExternalLink(AppLinks.DiscordInviteUrl));
            Assert.True(SafeLauncher.TryOpenExternalLink(AppLinks.FacebookProfileUrl));
            Assert.False(SafeLauncher.TryOpenExternalLink("javascript:alert(1)"));
            Assert.Equal(
                [
                    "https://github.com/ghoshshovon80-lang/v-mac-notch",
                    "https://discord.gg/KW2n6pPSf",
                    "https://www.facebook.com/share/1A2nXjcFwF/",
                ],
                launched);
        }
        finally
        {
            SafeLauncher.ExternalLinkOverride = previousOverride;
        }
    }

    [Fact]
    public void DocsScreenshots_RenderWhenRequested()
    {
        if (Environment.GetEnvironmentVariable("VNOTCH_CAPTURE_DOCS_SCREENSHOTS") != "1")
        {
            return;
        }

        Exception? failure = null;

        void ExecuteOnSta()
        {
            try
            {
                BackgroundTestWindows.EnsureApplicationResources();
                string repoRoot = FindRepoRoot();
                string outDir = Path.Combine(repoRoot, "Assets", "readme");
                Directory.CreateDirectory(outDir);

                var settings = new NotchSettings
                {
                    EnableDynamicIslandMode = true,
                    DynamicIslandWidth = 220,
                    DynamicIslandHeight = 38,
                    EnableSpotlight = false,
                    AutoCheckUpdates = false,
                    EnableWeather = false,
                };
                var settingsService = new FakeSettingsService(settings);
                var startupManager = new StubStartupManager(true);
                var settingsAppService = new SettingsApplicationService(settingsService, startupManager);

                string tempClipboardRoot = Path.Combine(Path.GetTempPath(), $"vnotch_docs_shot_{Guid.NewGuid():N}");
                Directory.CreateDirectory(tempClipboardRoot);
                try
                {
                    var services = new ServiceCollection();
                    ServiceConfigurator.ConfigureServices(services);
                    services.AddSingleton<ISettingsService>(settingsService);
                    services.AddSingleton<IStartupManager>(startupManager);
                    services.AddSingleton<ISettingsApplicationService>(settingsAppService);
                    services.AddSingleton<IMediaDetectionService>(new FakeMediaDetectionService());
                    services.AddSingleton<IDispatcherService>(new FakeDispatcherService());
                    services.AddSingleton<ISpotlightController>(new NoOpSpotlightController());
                    using ServiceProvider provider = services.BuildServiceProvider();

                    var clipboardStore = new ClipboardHistoryStore(tempClipboardRoot);
                    try
                    {
                        var mainWindow = new MainWindow(
                            settingsService,
                            provider.GetRequiredService<IMediaDetectionService>(),
                            provider.GetRequiredService<ShellViewModel>(),
                            provider.GetRequiredService<IUpdateService>(),
                            provider.GetRequiredService<IModuleLifecycleManager>(),
                            provider.GetRequiredService<BatteryModule>(),
                            provider.GetRequiredService<CalendarModule>(),
                            provider.GetRequiredService<BluetoothModule>(),
                            provider.GetRequiredService<PrivacyIndicatorModule>(),
                            provider.GetRequiredService<WeatherModule>(),
                            provider.GetRequiredService<SystemMonitorModule>(),
                            provider.GetRequiredService<ISpotlightController>(),
                            provider.GetRequiredService<NotchTransitionCoordinator>(),
                            clipboardStore,
                            provider.GetRequiredService<Func<AudioMixerService>>(),
                            provider.GetRequiredService<Func<IVolumeService>>(),
                            settingsAppService);
                        try
                        {
                            mainWindow.UpdateMainHardwareTelemetry(
                                new SystemMonitorInfo { CpuTempCelsius = 54.0, GpuTempCelsius = 61.0 },
                                new BatteryInfo { HasBattery = true, Percentage = 86, IsCharging = true });

                            // 1. Capture Collapsed / Idle Hardware Monitoring Pill
                            mainWindow.ExpandedContent.Visibility = Visibility.Collapsed;
                            mainWindow.ExpandedContent.Opacity = 0;
                            mainWindow.CollapsedContent.Visibility = Visibility.Visible;
                            mainWindow.CollapsedContent.Opacity = 1;
                            double idleWidth = (double)typeof(MainWindow)
                                .GetMethod("GetCollapsedWidth", BindingFlags.Instance | BindingFlags.NonPublic)!
                                .Invoke(mainWindow, null)!;
                            mainWindow.NotchBorder.Width = idleWidth;
                            mainWindow.NotchBorder.Height = 38;
                            mainWindow.NotchBorder.CornerRadius = new CornerRadius(19);
                            mainWindow.NotchBorder.Measure(new Size(idleWidth, 38));
                            mainWindow.NotchBorder.Arrange(new Rect(0, 0, idleWidth, 38));
                            mainWindow.NotchBorder.UpdateLayout();
                            SaveFramedVisualPng(mainWindow.NotchBorder, idleWidth, 38, Path.Combine(outDir, "idle-hardware-pill.png"));

                            // 2. Capture Expanded Notch Hub (Media Controls, Quick Clipboard & File Shelf, Calendar, Telemetry)
                            mainWindow.CollapsedContent.Visibility = Visibility.Collapsed;
                            mainWindow.CollapsedContent.Opacity = 0;
                            mainWindow.ExpandedContent.Visibility = Visibility.Visible;
                            mainWindow.ExpandedContent.Opacity = 1;
                            mainWindow.QuickClipboardPreviewText.Text = "git push -u origin main";
                            mainWindow.QuickFileShelfCountText.Text = "3 files";
                            const double expWidth = 500;
                            const double expHeight = 166;
                            mainWindow.NotchBorder.Width = expWidth;
                            mainWindow.NotchBorder.Height = expHeight;
                            mainWindow.NotchBorder.CornerRadius = new CornerRadius(24);
                            mainWindow.NotchBorder.Measure(new Size(expWidth, expHeight));
                            mainWindow.NotchBorder.Arrange(new Rect(0, 0, expWidth, expHeight));
                            mainWindow.NotchBorder.UpdateLayout();
                            SaveFramedVisualPng(mainWindow.NotchBorder, expWidth, expHeight, Path.Combine(outDir, "expanded-notch-hub.png"));
                        }
                        finally
                        {
                            mainWindow.Close();
                        }
                    }
                    finally
                    {
                        clipboardStore.DisposeAsync().AsTask().GetAwaiter().GetResult();
                    }
                }
                finally
                {
                    try { Directory.Delete(tempClipboardRoot, recursive: true); } catch { }
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        }

        if (Application.Current is { Dispatcher: { } existingDispatcher })
        {
            existingDispatcher.Invoke(ExecuteOnSta);
        }
        else
        {
            var sta = new Thread(ExecuteOnSta);
            sta.SetApartmentState(ApartmentState.STA);
            sta.Start();
            Assert.True(sta.Join(TimeSpan.FromSeconds(30)), "Timed out rendering documentation screenshots.");
        }

        if (failure != null)
        {
            throw new Exception("Documentation screenshot rendering failed.", failure);
        }
    }

    private static void SaveFramedVisualPng(FrameworkElement element, double width, double height, string outputPath)
    {
        const double padX = 28.0;
        const double padY = 18.0;
        double totalW = width + padX * 2;
        double totalH = height + padY * 2;

        var surface = new DrawingVisual();
        using (DrawingContext ctx = surface.RenderOpen())
        {
            var bgBrush = new LinearGradientBrush(
                Color.FromRgb(0x16, 0x1D, 0x2B),
                Color.FromRgb(0x0B, 0x0F, 0x17),
                new Point(0, 0),
                new Point(1, 1));
            ctx.DrawRoundedRectangle(bgBrush, new Pen(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), 1.0), new Rect(0, 0, totalW, totalH), 16, 16);
            ctx.DrawRectangle(
                new VisualBrush(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                null,
                new Rect(padX, padY, width, height));
        }

        const double dpi = 192.0;
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(totalW * (dpi / 96.0)),
            (int)Math.Ceiling(totalH * (dpi / 96.0)),
            dpi,
            dpi,
            PixelFormats.Pbgra32);
        bitmap.Render(surface);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using FileStream stream = File.Create(outputPath);
        encoder.Save(stream);
    }

    private sealed class StubStartupManager(bool initialEnabled) : IStartupManager
    {
        public bool Enabled { get; private set; } = initialEnabled;
        public bool IsAutoStartEnabled() => Enabled;
        public void SetAutoStart(bool enable) => Enabled = enable;
    }

    private sealed class NoOpSpotlightController : ISpotlightController
    {
        public bool IsHotkeyRegistered => false;
        public void Initialize(Window host, NotchSettings settings) { }
        public void ApplySettings(NotchSettings settings) { }
        public Task ShutdownAsync() => Task.CompletedTask;
        public void Dispose() { }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "V-Notch.sln")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new DirectoryNotFoundException("Could not locate V-Notch.sln.");
    }
}
