using GameModeTool.Core.Models;

namespace GameModeTool.Core.Services;

public static class FfmpegCommandBuilder
{
    public static string SelectVideoEncoder(
        VideoEncoderPreference preference,
        IReadOnlyCollection<string> availableEncoders)
    {
        bool Has(string enc) => availableEncoders.Any(e => string.Equals(e, enc, StringComparison.OrdinalIgnoreCase));

        return preference switch
        {
            VideoEncoderPreference.Nvenc when Has("h264_nvenc") => "h264_nvenc",
            VideoEncoderPreference.Amf when Has("h264_amf") => "h264_amf",
            VideoEncoderPreference.Qsv when Has("h264_qsv") => "h264_qsv",
            VideoEncoderPreference.CpuX264 => "libx264",
            VideoEncoderPreference.Auto =>
                Has("h264_nvenc") ? "h264_nvenc" :
                Has("h264_amf") ? "h264_amf" :
                Has("h264_qsv") ? "h264_qsv" :
                "libx264",
            _ => "libx264"
        };
    }

    public static string BuildRecordingArguments(
        RecordingOptions options,
        string outputFilePath,
        string selectedEncoder,
        MonitorCaptureRegion? monitorRegion = null)
    {
        var fps = Math.Clamp(options.FrameRate, 15, 120);
        var args = new List<string> { "-y", "-hide_banner", "-loglevel", "warning" };

        if (options.CaptureBackend == CaptureBackend.DdaGrab)
        {
            int outputIdx = monitorRegion is not null && monitorRegion.Index >= 0 ? monitorRegion.Index : 0;
            args.AddRange(new[]
            {
                "-f", "lavfi",
                "-i", $"ddagrab=output_idx={outputIdx}:framerate={fps}:draw_mouse={(options.DrawMouseCursor ? 1 : 0)},hwdownload,format=bgra"
            });
        }
        else
        {
            args.AddRange(new[]
            {
                "-f", "gdigrab",
                "-framerate", fps.ToString(),
                "-draw_mouse", options.DrawMouseCursor ? "1" : "0"
            });

            if (monitorRegion is not null && monitorRegion.Width > 0 && monitorRegion.Height > 0)
            {
                int evenWidth = monitorRegion.Width & ~1;
                int evenHeight = monitorRegion.Height & ~1;
                if (evenWidth > 0 && evenHeight > 0)
                {
                    args.AddRange(new[]
                    {
                        "-offset_x", monitorRegion.X.ToString(),
                        "-offset_y", monitorRegion.Y.ToString(),
                        "-video_size", $"{evenWidth}x{evenHeight}"
                    });
                }
            }

            args.AddRange(new[] { "-i", "desktop" });
        }

        if (options.CaptureSystemAudio && !string.IsNullOrWhiteSpace(options.AudioDeviceName))
        {
            args.AddRange(new[]
            {
                "-f", "dshow",
                "-i", $"audio={options.AudioDeviceName}"
            });
        }

        args.AddRange(BuildEncoderArguments(selectedEncoder, options.QualityPreset));

        if (options.CaptureSystemAudio && !string.IsNullOrWhiteSpace(options.AudioDeviceName))
        {
            args.AddRange(new[] { "-c:a", "aac", "-b:a", "192k" });
        }

        args.AddRange(new[]
        {
            "-pix_fmt", "yuv420p",
            "-movflags", "+frag_keyframe+empty_moov",
            $"\"{outputFilePath}\""
        });

        return string.Join(" ", args);
    }

    private static IEnumerable<string> BuildEncoderArguments(string encoder, VideoQualityPreset quality)
    {
        return encoder switch
        {
            "h264_nvenc" => quality switch
            {
                VideoQualityPreset.Performance => new[] { "-c:v", "h264_nvenc", "-preset", "p1", "-tune", "ll", "-cq", "28" },
                VideoQualityPreset.High => new[] { "-c:v", "h264_nvenc", "-preset", "p6", "-rc", "vbr", "-cq", "19" },
                _ => new[] { "-c:v", "h264_nvenc", "-preset", "p4", "-rc", "vbr", "-cq", "23" }
            },
            "h264_amf" => quality switch
            {
                VideoQualityPreset.Performance => new[] { "-c:v", "h264_amf", "-quality", "speed", "-rc", "cqp", "-qp_i", "28", "-qp_p", "28" },
                VideoQualityPreset.High => new[] { "-c:v", "h264_amf", "-quality", "quality", "-rc", "cqp", "-qp_i", "19", "-qp_p", "19" },
                _ => new[] { "-c:v", "h264_amf", "-quality", "balanced", "-rc", "cqp", "-qp_i", "23", "-qp_p", "23" }
            },
            "h264_qsv" => quality switch
            {
                VideoQualityPreset.Performance => new[] { "-c:v", "h264_qsv", "-preset", "veryfast", "-global_quality", "28" },
                VideoQualityPreset.High => new[] { "-c:v", "h264_qsv", "-preset", "slow", "-global_quality", "20" },
                _ => new[] { "-c:v", "h264_qsv", "-preset", "medium", "-global_quality", "23" }
            },
            _ => quality switch
            {
                VideoQualityPreset.Performance => new[] { "-c:v", "libx264", "-preset", "ultrafast", "-crf", "26" },
                VideoQualityPreset.High => new[] { "-c:v", "libx264", "-preset", "fast", "-crf", "18" },
                _ => new[] { "-c:v", "libx264", "-preset", "veryfast", "-crf", "22" }
            }
        };
    }

    public static HashSet<string> ParseAvailableEncoders(string ffmpegEncodersOutput)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(ffmpegEncodersOutput))
            return result;

        string[] targets = { "h264_nvenc", "h264_amf", "h264_qsv", "libx264" };
        foreach (var target in targets)
        {
            if (ffmpegEncodersOutput.Contains(target, StringComparison.OrdinalIgnoreCase))
                result.Add(target);
        }

        return result;
    }
}
