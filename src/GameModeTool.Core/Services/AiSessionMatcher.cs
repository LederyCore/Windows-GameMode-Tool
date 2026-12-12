using GameModeTool.Core.Models;

namespace GameModeTool.Core.Services;

public static class AiSessionMatcher
{
    private static readonly HashSet<string> SharedRuntimeProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "node", "bun", "deno", "python", "pythonw", "pwsh", "powershell", "cmd", "server"
    };

    /// <summary>
    /// Matches inspected processes against enabled rules.
    /// Excludes the current process (selfPid) so the tool never kills itself.
    /// </summary>
    public static List<DetectedAiSession> MatchProcesses(
        IEnumerable<InspectedProcess> processes,
        IEnumerable<AiSessionRule> rules,
        int selfPid = -1)
    {
        var enabledRules = rules.Where(r => r.Enabled).ToList();
        var results = new List<DetectedAiSession>();

        foreach (var proc in processes)
        {
            if (proc.Pid == selfPid || string.IsNullOrWhiteSpace(proc.ProcessName))
                continue;

            var normalizedName = NormalizeProcessName(proc.ProcessName);
            var matchedRule = FindBestMatchingRule(normalizedName, proc.CommandLine, enabledRules);
            if (matchedRule is null)
                continue;

            results.Add(new DetectedAiSession
            {
                RuleId = matchedRule.Id,
                DisplayName = matchedRule.DisplayName,
                Category = matchedRule.Category,
                Pid = proc.Pid,
                ProcessName = normalizedName,
                ExecutablePath = proc.ExecutablePath,
                CommandLine = proc.CommandLine,
                WorkingDirectory = proc.WorkingDirectory,
                WorkingSetBytes = proc.WorkingSetBytes,
                RestoreStrategy = matchedRule.RestoreStrategy,
                RestoreCommand = matchedRule.RestoreCommand,
                ServiceName = matchedRule.ServiceName,
                GracefulCloseFirst = matchedRule.GracefulCloseFirst,
                SelectedForShutdown = true
            });
        }

        return results
            .OrderBy(s => s.Category)
            .ThenBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(s => s.WorkingSetBytes)
            .ToList();
    }

    private static AiSessionRule? FindBestMatchingRule(
        string normalizedProcessName,
        string? commandLine,
        List<AiSessionRule> enabledRules)
    {
        AiSessionRule? fallbackMatch = null;

        foreach (var rule in enabledRules)
        {
            bool nameMatched = rule.ProcessNames.Any(
                p => string.Equals(NormalizeProcessName(p), normalizedProcessName, StringComparison.OrdinalIgnoreCase));

            if (!nameMatched)
                continue;

            bool isSharedRuntime = SharedRuntimeProcesses.Contains(normalizedProcessName);

            if (rule.CommandLineKeywords.Count > 0)
            {
                bool keywordMatched = !string.IsNullOrWhiteSpace(commandLine) &&
                    rule.CommandLineKeywords.Any(kw =>
                        !string.IsNullOrWhiteSpace(kw) &&
                        commandLine.Contains(kw, StringComparison.OrdinalIgnoreCase));

                if (keywordMatched)
                {
                    return rule;
                }

                // Direct dedicated binary names (e.g. "claude", "gemini", "codex") can match even when
                // command-line inspection is unavailable due to privilege boundaries.
                if (!isSharedRuntime)
                {
                    fallbackMatch ??= rule;
                }
            }
            else if (!isSharedRuntime)
            {
                fallbackMatch ??= rule;
            }
        }

        return fallbackMatch;
    }

    /// <summary>
    /// Deduplicates multi-process trees (e.g., Electron GPU/renderer helpers) into clean,
    /// one-entry-per-logical-session snapshot records while aggregating total freed memory.
    /// </summary>
    public static List<SavedAiSessionEntry> BuildRestoreEntries(IEnumerable<DetectedAiSession> stoppedSessions)
    {
        var grouped = new Dictionary<string, SavedAiSessionEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (var session in stoppedSessions)
        {
            var dedupeKey = GetLogicalSessionKey(session);
            if (grouped.TryGetValue(dedupeKey, out var existing))
            {
                existing.FreedMemoryBytes += session.WorkingSetBytes;

                // Prefer an entry that actually has a valid executable path or working directory.
                if (string.IsNullOrWhiteSpace(existing.ExecutablePath) && !string.IsNullOrWhiteSpace(session.ExecutablePath))
                    existing.ExecutablePath = session.ExecutablePath;
                if (string.IsNullOrWhiteSpace(existing.WorkingDirectory) && !string.IsNullOrWhiteSpace(session.WorkingDirectory))
                    existing.WorkingDirectory = session.WorkingDirectory;
                continue;
            }

            grouped[dedupeKey] = new SavedAiSessionEntry
            {
                RuleId = session.RuleId,
                DisplayName = session.DisplayName,
                Category = session.Category,
                ProcessName = session.ProcessName,
                ExecutablePath = session.ExecutablePath,
                Arguments = ExtractArguments(session.CommandLine, session.ExecutablePath),
                CommandLine = session.CommandLine,
                WorkingDirectory = session.WorkingDirectory,
                RestoreStrategy = session.RestoreStrategy,
                RestoreCommand = session.RestoreCommand,
                ServiceName = session.ServiceName,
                FreedMemoryBytes = session.WorkingSetBytes,
                StoppedAtUtc = DateTimeOffset.UtcNow
            };
        }

        return grouped.Values
            .OrderBy(e => e.Category)
            .ThenBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string ResolveRestoreCommand(SavedAiSessionEntry entry)
    {
        var template = entry.RestoreCommand;
        if (string.IsNullOrWhiteSpace(template))
        {
            return !string.IsNullOrWhiteSpace(entry.ExecutablePath)
                ? $"\"{entry.ExecutablePath}\" {entry.Arguments}".Trim()
                : entry.ProcessName;
        }

        var exeValue = !string.IsNullOrWhiteSpace(entry.ExecutablePath)
            ? $"\"{entry.ExecutablePath}\""
            : entry.ProcessName;

        return template
            .Replace("{cwd}", entry.WorkingDirectory ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("{exe}", exeValue, StringComparison.OrdinalIgnoreCase)
            .Replace("{args}", entry.Arguments ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();
    }

    /// <summary>
    /// Builds Windows Terminal (wt.exe) arguments to reopen multiple CLI sessions in cleanly titled tabs.
    /// </summary>
    public static string BuildWindowsTerminalMultiTabArguments(IEnumerable<SavedAiSessionEntry> cliEntries)
    {
        var tabParts = new List<string>();
        foreach (var entry in cliEntries)
        {
            var title = EscapeQuotes(entry.DisplayName);
            var cmd = EscapeQuotes(ResolveRestoreCommand(entry));
            var cwdPart = !string.IsNullOrWhiteSpace(entry.WorkingDirectory)
                ? $"-d \"{EscapeQuotes(entry.WorkingDirectory)}\" "
                : string.Empty;

            tabParts.Add($"new-tab --title \"{title}\" {cwdPart}powershell.exe -NoExit -Command \"{cmd}\"");
        }

        return string.Join(" ; ", tabParts);
    }

    public static string NormalizeProcessName(string name)
    {
        var trimmed = name.Trim();
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^4]
            : trimmed;
    }

    public static string? ExtractArguments(string? commandLine, string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
            return null;

        var span = commandLine.Trim();
        if (span.StartsWith('"'))
        {
            int closing = span.IndexOf('"', 1);
            if (closing > 0 && closing + 1 < span.Length)
                return span[(closing + 1)..].Trim();
            return null;
        }

        if (!string.IsNullOrWhiteSpace(executablePath) &&
            span.StartsWith(executablePath, StringComparison.OrdinalIgnoreCase))
        {
            return span[executablePath.Length..].Trim();
        }

        int firstSpace = span.IndexOf(' ');
        return firstSpace > 0 ? span[(firstSpace + 1)..].Trim() : null;
    }

    private static string GetLogicalSessionKey(DetectedAiSession session)
    {
        return session.RestoreStrategy switch
        {
            RestoreStrategy.TerminalCommand =>
                $"cli|{session.RuleId}|{session.WorkingDirectory?.TrimEnd('\\', '/') ?? "default"}",
            RestoreStrategy.ServiceOrDaemon =>
                $"svc|{session.RuleId}|{session.ServiceName ?? session.ProcessName}",
            _ =>
                $"app|{session.RuleId}|{session.ExecutablePath ?? session.ProcessName}"
        };
    }

    private static string EscapeQuotes(string input) => input.Replace("\"", "\\\"");
}
