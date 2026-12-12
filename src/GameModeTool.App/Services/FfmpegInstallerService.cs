using System.IO;
using System.IO.Compression;
using System.Net.Http;
using GameModeTool.Core.Services;

namespace GameModeTool.App.Services;

/// <summary>
/// Downloads and extracts a portable Windows x64 FFmpeg binary directly into
/// %LocalAppData%\GameModeTool\bin\ffmpeg.exe without requiring winget, chocolatey, or admin rights.
/// </summary>
public sealed class FfmpegInstallerService
{
    private static readonly string[] DownloadMirrors =
    {
        "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip",
        "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip"
    };

    public static string ManagedFfmpegPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GameModeTool",
        "bin",
        "ffmpeg.exe");

    public async Task<(bool Success, string? InstalledPath, string Message)> DownloadAndInstallAsync(
        IProgress<(int Percent, string Status)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var targetDir = Path.GetDirectoryName(ManagedFfmpegPath)!;
        Directory.CreateDirectory(targetDir);

        var tempZip = Path.Combine(Path.GetTempPath(), $"gamemode_ffmpeg_{Guid.NewGuid():N}.zip");
        Exception? lastError = null;

        try
        {
            using var http = new HttpClient
            {
                Timeout = TimeSpan.FromMinutes(10)
            };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("WindowsGameModeHUD/1.0");

            bool downloaded = false;
            foreach (var mirrorUrl in DownloadMirrors)
            {
                try
                {
                    var host = new Uri(mirrorUrl).Host;
                    progress?.Report((2, AppLocalizer.T(
                        $"Connecting to FFmpeg mirror... ({host})",
                        $"FFmpeg 다운로드 연결 중... ({host})")));
                    using var response = await http.GetAsync(mirrorUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                    response.EnsureSuccessStatusCode();

                    long? totalBytes = response.Content.Headers.ContentLength;
                    await using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken);
                    await using var fileStream = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

                    var buffer = new byte[81920];
                    long totalRead = 0;
                    int lastReportedPct = -1;

                    while (true)
                    {
                        int read = await contentStream.ReadAsync(buffer, cancellationToken);
                        if (read == 0) break;

                        await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                        totalRead += read;

                        if (totalBytes.HasValue && totalBytes.Value > 0)
                        {
                            int pct = Math.Clamp((int)((totalRead * 85L) / totalBytes.Value), 5, 85);
                            if (pct != lastReportedPct)
                            {
                                lastReportedPct = pct;
                                double mbDone = totalRead / (1024.0 * 1024.0);
                                double mbTotal = totalBytes.Value / (1024.0 * 1024.0);
                                progress?.Report((pct, AppLocalizer.T(
                                    $"Downloading FFmpeg... {mbDone:F1} / {mbTotal:F1} MB ({pct}%)",
                                    $"FFmpeg 다운로드 중... {mbDone:F1} / {mbTotal:F1} MB ({pct}%)")));
                            }
                        }
                        else
                        {
                            double mbDone = totalRead / (1024.0 * 1024.0);
                            progress?.Report((40, AppLocalizer.T(
                                $"Downloading FFmpeg... {mbDone:F1} MB",
                                $"FFmpeg 다운로드 중... {mbDone:F1} MB")));
                        }
                    }

                    downloaded = true;
                    break;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    lastError = ex;
                }
            }

            if (!downloaded)
            {
                return (false, null, AppLocalizer.T(
                    $"FFmpeg download failed: {lastError?.Message ?? "Please check your network connection."}",
                    $"FFmpeg 다운로드 실패: {lastError?.Message ?? "네트워크 연결을 확인해 주세요."}"));
            }

            progress?.Report((90, AppLocalizer.T(
                "Extracting ffmpeg.exe...",
                "압축 해제 및 ffmpeg.exe 추출 중...")));

            string? extractedPath = await Task.Run(() => ExtractFfmpegBinary(tempZip, ManagedFfmpegPath), cancellationToken);
            if (string.IsNullOrWhiteSpace(extractedPath) || !File.Exists(extractedPath))
            {
                return (false, null, AppLocalizer.T(
                    "Could not locate ffmpeg.exe inside the downloaded archive.",
                    "다운로드한 압축 파일에서 ffmpeg.exe를 찾지 못했습니다."));
            }

            progress?.Report((100, AppLocalizer.T("FFmpeg installed!", "FFmpeg 설치 완료!")));
            return (true, extractedPath, AppLocalizer.T(
                $"FFmpeg installed successfully: {extractedPath}",
                $"FFmpeg 자동 설치 완료: {extractedPath}"));
        }
        catch (OperationCanceledException)
        {
            return (false, null, AppLocalizer.T("FFmpeg installation canceled.", "FFmpeg 설치가 취소되었습니다."));
        }
        catch (Exception ex)
        {
            return (false, null, AppLocalizer.T($"FFmpeg install error: {ex.Message}", $"FFmpeg 설치 오류: {ex.Message}"));
        }
        finally
        {
            try
            {
                if (File.Exists(tempZip))
                    File.Delete(tempZip);
            }
            catch { /* ignore cleanup errors */ }
        }
    }

    private static string? ExtractFfmpegBinary(string zipPath, string destinationPath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var entry = archive.Entries.FirstOrDefault(e =>
            e.Name.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase));

        if (entry is null)
            return null;

        var tempOut = destinationPath + ".new";
        entry.ExtractToFile(tempOut, overwrite: true);
        File.Move(tempOut, destinationPath, overwrite: true);
        return destinationPath;
    }
}
