using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DesignOps.App.Services;
using DesignOps.Core.Contracts;
using DesignOps.Core.Settings;
using DesignOps.Core.Typography;
using DesignOps.Infrastructure.Settings;
using DesignOps.Windows.Services;

namespace DesignOps.App;

/// <summary>Exercises real WPF and local services; never constructs any desktop integration.</summary>
internal static class SmokeRunner
{
    public static async Task<int> RunAsync(string outputDirectory, Dispatcher dispatcher)
    {
        var report = new Dictionary<string, object?>
        {
            ["mode"] = "isolated-wpf-smoke",
            ["utc"] = DateTimeOffset.UtcNow,
            ["globalHotkeysUsed"] = false,
            ["systemClipboardUsed"] = false,
            ["trayUsed"] = false,
            ["audioUsed"] = false,
            ["networkUsed"] = false
        };
        MainWindow? window = null;
        SettingsWindow? settingsWindow = null;
        string? output = null;
        var exitCode = 1;
        try
        {
            output = Path.GetFullPath(outputDirectory);
            Directory.CreateDirectory(output);
            var settingsPath = Path.Combine(output, $"settings-roundtrip-{Guid.NewGuid():N}.json");
            var store = new JsonSettingsStore(settingsPath);
            var firstLoad = await store.LoadAsync();
            if (firstLoad.Status != SettingsLoadStatus.DefaultsNotFound) throw new InvalidOperationException("Unexpected initial settings status.");
            var saved = firstLoad.Settings with { TypographyProfile = TypographyProfile.English };
            await store.SaveAsync(saved);
            var reloaded = await store.LoadAsync();
            var settingsRoundtrip = reloaded.Status == SettingsLoadStatus.Loaded && reloaded.Settings == saved;
            if (!settingsRoundtrip) throw new InvalidOperationException("Settings roundtrip failed.");
            report["settingsRoundtrip"] = true;
            report["settingsFile"] = settingsPath;

            var typography = new LocalTypographyService();
            var expected = typography.Transform(MainWindow.ExampleText, new TypographyOptions(TypographyProfile.Russian));
            var clipboard = new ForbiddenSmokeClipboard();
            window = new MainWindow(typography, clipboard, () => { }, TypographyProfile.Russian)
            {
                ShowActivated = false, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000
            };
            window.SetRuntimeStatus(HotkeyLabel.Format(firstLoad.Settings.PrimaryHotkey), false, true, null);
            await window.InitializeCommandCenterAsync(new SmokeAssistantHost(), Path.Combine(output, "smoke-user-data"));
            window.Show();
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            window.LoadExampleAndTransform();
            window.UpdateLayout();
            if (window.PreviewText != expected.Text || !expected.Changed)
                throw new InvalidOperationException("Workbench typography preview failed.");
            report["typographyPreview"] = true;
            report["protectedUrlPreserved"] = window.PreviewText.Contains("https://example.com/design?size=10&mode=preview", StringComparison.Ordinal);
            report["previewTransitions"] = window.CheckPreviewTransitionsForSmoke();
            if (!(bool)report["protectedUrlPreserved"]! || !(bool)report["previewTransitions"]!)
                throw new InvalidOperationException("Workbench preview state check failed.");
            var previewPath = Path.Combine(output, "typography-preview.png");
            RenderContent(window, previewPath);
            report["previewPng"] = previewPath;
            var scenarios = await window.RunCommandCenterSmokeAsync(output);
            report["commandCenterScenarios"] = scenarios;
            if (scenarios.Values.Any(passed => !passed)) throw new InvalidOperationException("Command center scenario failed.");
            foreach (var section in new[] { "home", "assistant", "symbols", "snippets", "prompts", "composer", "buffer", "launchers", "voice", "settings", "help" })
            {
                window.NavigateSection(section);
                await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                RenderContent(window, Path.Combine(output, $"{section}-preview.png"));
            }

            var coordinator = new SettingsCoordinator(store, new ForbiddenSmokeHotkeys(), reloaded, () => { });
            settingsWindow = new SettingsWindow(coordinator)
            {
                ShowActivated = false, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000
            };
            settingsWindow.Show();
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var settingsPng = Path.Combine(output, "settings-preview.png");
            RenderContent(settingsWindow, settingsPng);
            report["settingsPng"] = settingsPng;
            if (clipboard.RequestCount != 0) throw new InvalidOperationException("Smoke attempted clipboard access.");
            report["clipboardRequestCount"] = clipboard.RequestCount;
            report["success"] = true;
            exitCode = 0;
        }
        catch (Exception ex)
        {
            report["success"] = false;
            report["errorType"] = ex.GetType().FullName;
            report["error"] = ex.Message;
        }
        finally
        {
            settingsWindow?.Close();
            window?.CloseForShutdown();
            if (output is not null)
            {
                try
                {
                    await File.WriteAllTextAsync(Path.Combine(output, "smoke-report.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { exitCode = 1; }
            }
        }
        return exitCode;
    }

    private static void RenderContent(Window window, string path)
    {
        window.UpdateLayout();
        if (window.Content is not FrameworkElement content) throw new InvalidOperationException("Missing WPF content.");
        var margin = content.Margin;
        var width = (int)Math.Ceiling(content.ActualWidth + margin.Left + margin.Right);
        var height = (int)Math.Ceiling(content.ActualHeight + margin.Top + margin.Bottom);
        if (width < 100 || height < 100) throw new InvalidOperationException("Window did not complete layout.");
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        // Preserve the client area's outer margins and actual content size, excluding window chrome.
        var contentBrush = new VisualBrush(content);
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(window.Background, null, new Rect(0, 0, width, height));
            drawing.DrawRectangle(contentBrush, null,
                new Rect(margin.Left, margin.Top, content.ActualWidth, content.ActualHeight));
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private sealed class ForbiddenSmokeClipboard : ITextCopyService
    {
        public int RequestCount { get; private set; }
        public Task<CopyTextResult> CopyAsync(string text, CancellationToken cancellationToken = default)
        {
            RequestCount++;
            throw new InvalidOperationException("Clipboard is forbidden in smoke mode.");
        }
    }

    private sealed class ForbiddenSmokeHotkeys : IHotkeyService
    {
        public IReadOnlyList<string> RegisteredHotkeysStatus => [];
        public bool RegisterHotkey(int id, HotkeyModifiers modifiers, uint key, Action callback) => throw new InvalidOperationException("Hotkeys are forbidden in smoke mode.");
        public void UnregisterHotkey(int id) => throw new InvalidOperationException("Hotkeys are forbidden in smoke mode.");
    }
}
