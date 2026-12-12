namespace GameModeTool.Core.Models;

public enum VideoEncoderPreference
{
    Auto,
    Nvenc,
    Amf,
    Qsv,
    CpuX264
}

public enum CaptureBackend
{
    GdiGrab,
    DdaGrab
}

public enum ScreenshotCaptureMode
{
    PrimaryMonitor,
    AllMonitors,
    ActiveWindow
}

public enum VideoQualityPreset
{
    Performance,
    Balanced,
    High
}

public sealed record MonitorCaptureRegion(int Index, int X, int Y, int Width, int Height);

public sealed class RecordingOptions
{
    public string FfmpegPath { get; set; } = "ffmpeg";
    public string ScreenshotsDirectory { get; set; } = string.Empty;
    public string RecordingsDirectory { get; set; } = string.Empty;
    public ScreenshotCaptureMode ScreenshotMode { get; set; } = ScreenshotCaptureMode.PrimaryMonitor;
    public bool CopyScreenshotToClipboard { get; set; } = true;
    public bool HideHudDuringScreenshot { get; set; } = true;
    public string ScreenshotFormat { get; set; } = "png";

    /// <summary>0-based monitor index to record; -1 captures all monitors combined.</summary>
    public int MonitorIndex { get; set; } = 0;
    public VideoEncoderPreference EncoderPreference { get; set; } = VideoEncoderPreference.Auto;
    public CaptureBackend CaptureBackend { get; set; } = CaptureBackend.GdiGrab;
    public VideoQualityPreset QualityPreset { get; set; } = VideoQualityPreset.Balanced;
    public int FrameRate { get; set; } = 60;
    public bool CaptureSystemAudio { get; set; } = false;
    public string? AudioDeviceName { get; set; }
    public bool DrawMouseCursor { get; set; } = true;
}
