using System.Diagnostics;
using GameModeTool.Core.Models;
using GameModeTool.Core.Services;

namespace GameModeTool.App.Services;

public sealed class GameAutoDetectorService
{
    private string? _activeWatchedGame;

    public string? ActiveWatchedGame => _activeWatchedGame;

    public event EventHandler<string>? WatchedGameStarted;
    public event EventHandler<string>? WatchedGameExited;

    public void Poll(OptimizationSettings settings)
    {
        if (settings.WatchedGameProcesses.Count == 0)
        {
            _activeWatchedGame = null;
            return;
        }

        var watchedSet = new HashSet<string>(
            settings.WatchedGameProcesses
                .Where(g => !string.IsNullOrWhiteSpace(g))
                .Select(AiSessionMatcher.NormalizeProcessName),
            StringComparer.OrdinalIgnoreCase);

        string? foundGame = null;
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (watchedSet.Contains(proc.ProcessName))
                {
                    foundGame = proc.ProcessName;
                    break;
                }
            }
            catch
            {
                // ignore
            }
            finally
            {
                proc.Dispose();
            }
        }

        if (foundGame is not null && _activeWatchedGame is null)
        {
            _activeWatchedGame = foundGame;
            if (settings.AutoOptimizeOnGameLaunch)
                WatchedGameStarted?.Invoke(this, foundGame);
        }
        else if (foundGame is null && _activeWatchedGame is not null)
        {
            var exited = _activeWatchedGame;
            _activeWatchedGame = null;
            if (settings.AutoRestoreOnGameExit)
                WatchedGameExited?.Invoke(this, exited);
        }
        else
        {
            _activeWatchedGame = foundGame;
        }
    }
}
