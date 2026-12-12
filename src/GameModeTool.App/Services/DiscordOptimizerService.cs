using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using GameModeTool.App.Native;
using GameModeTool.Core.Models;
using GameModeTool.Core.Services;

namespace GameModeTool.App.Services;

public sealed class DiscordOptimizerService
{
    private static readonly string[] DiscordProcessNames = { "Discord", "DiscordPTB", "DiscordCanary" };
    private static readonly HttpClient WebhookHttp = new() { Timeout = TimeSpan.FromSeconds(15) };

    public async Task<string?> ApplyGameModeAsync(DiscordSettings settings, OptimizationSnapshot snapshot)
    {
        if (settings.ActionDuringGameMode == DiscordActionMode.KeepRunning)
            return null;

        var discordProcs = FindDiscordProcesses();
        if (discordProcs.Count == 0)
            return null;

        try
        {
            if (settings.ActionDuringGameMode == DiscordActionMode.LowPriorityAndTrim)
            {
                int lowered = 0;
                int trimmed = 0;

                foreach (var proc in discordProcs)
                {
                    try
                    {
                        proc.PriorityClass = ProcessPriorityClass.BelowNormal;
                        lowered++;
                    }
                    catch { /* ignore protected */ }

                    try
                    {
                        IntPtr handle = Win32Interop.OpenProcess(
                            Win32Interop.PROCESS_SET_QUOTA | Win32Interop.PROCESS_QUERY_LIMITED_INFORMATION,
                            false,
                            proc.Id);
                        if (handle != IntPtr.Zero)
                        {
                            try
                            {
                                if (Win32Interop.EmptyWorkingSet(handle))
                                    trimmed++;
                            }
                            finally
                            {
                                Win32Interop.CloseHandle(handle);
                            }
                        }
                    }
                    catch { /* ignore */ }
                }

                snapshot.DiscordPriorityLowered = true;
                return AppLocalizer.T(
                    $"Discord low-load mode applied (voice kept, {lowered} process(es) lowered / {trimmed} RAM trimmed)",
                    $"Discord 저부하 최적화 적용 (음성 유지, 프로세스 {lowered}개 우선순위 낮춤 / {trimmed}개 RAM 정리)");
            }

            if (settings.ActionDuringGameMode == DiscordActionMode.CloseAndRestore)
            {
                // Capture Discord executable path before closing.
                foreach (var proc in discordProcs)
                {
                    try
                    {
                        var path = proc.MainModule?.FileName;
                        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                        {
                            snapshot.StoppedDiscordExecutablePath = path;
                            break;
                        }
                    }
                    catch { /* ignore */ }
                }

                foreach (var proc in discordProcs)
                {
                    try
                    {
                        if (proc.MainWindowHandle != IntPtr.Zero)
                            proc.CloseMainWindow();
                    }
                    catch { /* ignore */ }
                }

                await Task.Delay(1200);

                int closed = 0;
                foreach (var proc in discordProcs)
                {
                    try
                    {
                        if (!proc.HasExited)
                        {
                            proc.Kill(entireProcessTree: true);
                            proc.WaitForExit(1000);
                        }
                        closed++;
                    }
                    catch { /* ignore */ }
                }

                return AppLocalizer.T(
                    $"Closed Discord ({closed} process(es), will auto-relaunch on restore)",
                    $"Discord 완전 종료 완료 (프로세스 {closed}개, 복구 시 자동 재실행)");
            }

            return null;
        }
        finally
        {
            foreach (var p in discordProcs)
                p.Dispose();
        }
    }

    public string? Restore(OptimizationSnapshot snapshot)
    {
        if (snapshot.DiscordPriorityLowered)
        {
            var procs = FindDiscordProcesses();
            int restored = 0;
            try
            {
                foreach (var p in procs)
                {
                    try
                    {
                        p.PriorityClass = ProcessPriorityClass.Normal;
                        restored++;
                    }
                    catch { /* ignore */ }
                }
            }
            finally
            {
                foreach (var p in procs)
                    p.Dispose();
            }

            if (restored > 0)
                return AppLocalizer.T(
                    $"Restored Discord priority to Normal ({restored} process(es))",
                    $"Discord 우선순위 정상(Normal) 복원 완료 ({restored}개)");
        }

        if (!string.IsNullOrWhiteSpace(snapshot.StoppedDiscordExecutablePath))
        {
            try
            {
                var exePath = snapshot.StoppedDiscordExecutablePath;
                var exeName = Path.GetFileName(exePath);
                var appDir = Path.GetDirectoryName(exePath);
                var parentDir = appDir is not null ? Directory.GetParent(appDir)?.FullName : null;
                var updateExe = parentDir is not null ? Path.Combine(parentDir, "Update.exe") : null;

                // Discord on Windows uses Squirrel's Update.exe --processStart Discord.exe
                if (!string.IsNullOrWhiteSpace(updateExe) && File.Exists(updateExe))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = updateExe,
                        Arguments = $"--processStart {exeName}",
                        WorkingDirectory = parentDir!,
                        UseShellExecute = true
                    });
                    return AppLocalizer.T("Relaunched Discord", "Discord 자동 재실행 완료");
                }

                if (File.Exists(exePath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = exePath,
                        WorkingDirectory = appDir ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                        UseShellExecute = true
                    });
                    return AppLocalizer.T("Relaunched Discord", "Discord 자동 재실행 완료");
                }
            }
            catch (Exception ex)
            {
                return AppLocalizer.T(
                    $"[Warn] Failed to relaunch Discord: {ex.Message}",
                    $"[경고] Discord 재실행 실패: {ex.Message}");
            }
        }

        return null;
    }

    public async Task<(bool Success, string Message)> SendScreenshotToWebhookAsync(string webhookUrl, string imagePath)
    {
        if (string.IsNullOrWhiteSpace(webhookUrl) || !Uri.TryCreate(webhookUrl.Trim(), UriKind.Absolute, out var uri))
            return (false, AppLocalizer.T("Invalid Discord Webhook URL.", "유효하지 않은 Discord Webhook URL입니다."));

        if (!File.Exists(imagePath))
            return (false, AppLocalizer.T("Screenshot file not found.", "전송할 스크린샷 파일이 없습니다."));

        try
        {
            using var form = new MultipartFormDataContent();
            var bytes = await File.ReadAllBytesAsync(imagePath);
            var fileContent = new ByteArrayContent(bytes);
            var ext = Path.GetExtension(imagePath).ToLowerInvariant();
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(ext == ".jpg" || ext == ".jpeg" ? "image/jpeg" : "image/png");
            form.Add(fileContent, "file", Path.GetFileName(imagePath));
            form.Add(new StringContent(AppLocalizer.T(
                $"📸 **GameMode HUD Screenshot** (`{DateTime.Now:yyyy-MM-dd HH:mm:ss}`)",
                $"📸 **GameMode HUD 스크린샷** (`{DateTime.Now:yyyy-MM-dd HH:mm:ss}`)")), "content");

            using var resp = await WebhookHttp.PostAsync(uri, form);
            if (resp.IsSuccessStatusCode)
                return (true, AppLocalizer.T("Screenshot sent to Discord channel", "Discord 채널로 스크린샷 전송 완료"));

            return (false, AppLocalizer.T(
                $"Discord upload failed (HTTP {(int)resp.StatusCode})",
                $"Discord 전송 실패 (HTTP {(int)resp.StatusCode})"));
        }
        catch (Exception ex)
        {
            return (false, AppLocalizer.T($"Discord upload error: {ex.Message}", $"Discord 전송 오류: {ex.Message}"));
        }
    }

    private static List<Process> FindDiscordProcesses()
    {
        var list = new List<Process>();
        foreach (var name in DiscordProcessNames)
        {
            try
            {
                list.AddRange(Process.GetProcessesByName(name));
            }
            catch { /* ignore */ }
        }
        return list;
    }
}
