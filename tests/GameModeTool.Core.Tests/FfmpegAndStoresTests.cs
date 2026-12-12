using GameModeTool.Core.Models;
using GameModeTool.Core.Services;
using Xunit;

namespace GameModeTool.Core.Tests;

public class FfmpegAndStoresTests
{
    [Fact]
    public void SelectVideoEncoder_PrefersNvencThenAmfThenQsvThenCpu()
    {
        var all = new[] { "libx264", "h264_qsv", "h264_amf", "h264_nvenc" };
        Assert.Equal("h264_nvenc", FfmpegCommandBuilder.SelectVideoEncoder(VideoEncoderPreference.Auto, all));

        var amdOnly = new[] { "libx264", "h264_amf" };
        Assert.Equal("h264_amf", FfmpegCommandBuilder.SelectVideoEncoder(VideoEncoderPreference.Auto, amdOnly));

        var cpuOnly = new[] { "libx264" };
        Assert.Equal("libx264", FfmpegCommandBuilder.SelectVideoEncoder(VideoEncoderPreference.Nvenc, cpuOnly));
    }

    [Fact]
    public void BuildRecordingArguments_CreatesValidNvencAndDdaGrabArguments()
    {
        var options = new RecordingOptions
        {
            CaptureBackend = CaptureBackend.DdaGrab,
            FrameRate = 60,
            QualityPreset = VideoQualityPreset.High,
            DrawMouseCursor = true,
            CaptureSystemAudio = true,
            AudioDeviceName = "Stereo Mix"
        };

        var region = new MonitorCaptureRegion(1, 2560, 0, 1920, 1080);
        var args = FfmpegCommandBuilder.BuildRecordingArguments(options, @"C:\Videos\clip.mp4", "h264_nvenc", region);

        Assert.Contains("ddagrab=output_idx=1:framerate=60:draw_mouse=1", args);
        Assert.Contains("-c:v h264_nvenc", args);
        Assert.Contains("-i audio=Stereo Mix", args);
        Assert.Contains("-c:a aac", args);
        Assert.Contains("\"C:\\Videos\\clip.mp4\"", args);
    }

    [Fact]
    public void BuildRecordingArguments_AppliesMonitorOffsetAndEvenVideoSizeForGdiGrab()
    {
        var options = new RecordingOptions
        {
            CaptureBackend = CaptureBackend.GdiGrab,
            FrameRate = 60,
            DrawMouseCursor = true
        };

        var region = new MonitorCaptureRegion(1, 2560, 0, 1921, 1081);
        var args = FfmpegCommandBuilder.BuildRecordingArguments(options, @"C:\Videos\mon2.mp4", "h264_nvenc", region);

        Assert.Contains("-offset_x 2560 -offset_y 0 -video_size 1920x1080 -i desktop", args);
    }

    [Fact]
    public void SettingsAndSnapshotStores_RoundTripSafely()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "GameModeToolTests_" + Guid.NewGuid().ToString("N"));
        try
        {
            var settingsStore = new SettingsStore(tempDir);
            var settings = settingsStore.Load();
            Assert.NotEmpty(settings.AiRules);
            Assert.Equal(6, settings.Hotkeys.Count);

            settings.Hud.Opacity = 0.75;
            settings.Hud.ShowFpsCounter = true;
            settings.Hud.ShowFrameTimeMs = false;
            settings.Discord.ActionDuringGameMode = DiscordActionMode.CloseAndRestore;
            settings.Discord.AutoShareScreenshotsToWebhook = true;
            settings.Discord.ScreenshotWebhookUrl = "https://discord.com/api/webhooks/123/abc";
            settings.Optimization.AutoOptimizeOnGameLaunch = true;
            settingsStore.Save(settings);

            var reloaded = settingsStore.Load();
            Assert.Equal(0.75, reloaded.Hud.Opacity);
            Assert.True(reloaded.Hud.ShowFpsCounter);
            Assert.False(reloaded.Hud.ShowFrameTimeMs);
            Assert.Equal(DiscordActionMode.CloseAndRestore, reloaded.Discord.ActionDuringGameMode);
            Assert.True(reloaded.Discord.AutoShareScreenshotsToWebhook);
            Assert.Equal("https://discord.com/api/webhooks/123/abc", reloaded.Discord.ScreenshotWebhookUrl);
            Assert.True(reloaded.Optimization.AutoOptimizeOnGameLaunch);

            var snapshotStore = new SnapshotStore(tempDir);
            var snap = new OptimizationSnapshot
            {
                IsGameModeActive = true,
                PreviousPowerPlanGuid = "381b4222-f694-41f0-9685-ff5bb260df2e",
                StoppedSessions =
                {
                    new SavedAiSessionEntry
                    {
                        RuleId = "cli-gemini",
                        DisplayName = "Gemini CLI",
                        WorkingDirectory = @"C:\Dev\App",
                        FreedMemoryBytes = 256 * 1024 * 1024
                    }
                }
            };

            snapshotStore.Save(snap);
            var loadedSnap = snapshotStore.Load();
            Assert.NotNull(loadedSnap);
            Assert.True(loadedSnap!.IsGameModeActive);
            Assert.Single(loadedSnap.StoppedSessions);
            Assert.Equal(256.0, loadedSnap.TotalFreedMemoryMb);

            snapshotStore.Clear();
            Assert.Null(snapshotStore.Load());
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
