using GameModeTool.Core.Models;
using GameModeTool.Core.Services;
using Xunit;

namespace GameModeTool.Core.Tests;

public class AiSessionMatcherTests
{
    [Fact]
    public void MatchProcesses_DistinguishesCliAgentsRunningUnderNode()
    {
        var rules = DefaultRulesProvider.CreateDefaultRules();
        var processes = new List<InspectedProcess>
        {
            new()
            {
                Pid = 1001,
                ProcessName = "node",
                CommandLine = "\"C:\\Program Files\\nodejs\\node.exe\" \"C:\\Users\\me\\AppData\\Roaming\\npm\\node_modules\\@anthropic-ai\\claude-code\\cli.js\"",
                WorkingDirectory = @"C:\Projects\MyApp",
                WorkingSetBytes = 350 * 1024 * 1024
            },
            new()
            {
                Pid = 1002,
                ProcessName = "node",
                CommandLine = "\"C:\\Program Files\\nodejs\\node.exe\" \"C:\\Users\\me\\AppData\\Roaming\\npm\\node_modules\\@google\\gemini-cli\\dist\\index.js\"",
                WorkingDirectory = @"C:\Projects\Other",
                WorkingSetBytes = 280 * 1024 * 1024
            },
            new()
            {
                Pid = 1003,
                ProcessName = "node",
                CommandLine = "\"C:\\Program Files\\nodejs\\node.exe\" \"C:\\Projects\\MyWeb\\vite.js\"",
                WorkingDirectory = @"C:\Projects\MyWeb",
                WorkingSetBytes = 200 * 1024 * 1024
            },
            new()
            {
                Pid = 1004,
                ProcessName = "ollama_llama_server",
                ExecutablePath = @"C:\Users\me\AppData\Local\Programs\Ollama\ollama_llama_server.exe",
                WorkingSetBytes = 4096L * 1024 * 1024
            }
        };

        var matched = AiSessionMatcher.MatchProcesses(processes, rules, selfPid: 9999);

        Assert.Equal(3, matched.Count);
        Assert.Contains(matched, m => m.RuleId == "cli-claude-code" && m.Pid == 1001);
        Assert.Contains(matched, m => m.RuleId == "cli-gemini" && m.Pid == 1002);
        Assert.Contains(matched, m => m.RuleId == "local-ollama" && m.Pid == 1004);
        Assert.DoesNotContain(matched, m => m.Pid == 1003); // Regular Vite node process must NOT be touched!
    }

    [Fact]
    public void BuildRestoreEntries_DeduplicatesElectronMultiProcessAppsAndSumsMemory()
    {
        var sessions = new List<DetectedAiSession>
        {
            new()
            {
                RuleId = "desktop-claude",
                DisplayName = "Claude Desktop",
                Category = AiSessionCategory.DesktopApp,
                Pid = 2001,
                ProcessName = "Claude",
                ExecutablePath = @"C:\Users\me\AppData\Local\AnthropicClaude\Claude.exe",
                RestoreStrategy = RestoreStrategy.Executable,
                WorkingSetBytes = 300 * 1024 * 1024
            },
            new()
            {
                RuleId = "desktop-claude",
                DisplayName = "Claude Desktop",
                Category = AiSessionCategory.DesktopApp,
                Pid = 2002,
                ProcessName = "Claude",
                ExecutablePath = @"C:\Users\me\AppData\Local\AnthropicClaude\Claude.exe",
                CommandLine = "\"C:\\Users\\me\\AppData\\Local\\AnthropicClaude\\Claude.exe\" --type=renderer",
                RestoreStrategy = RestoreStrategy.Executable,
                WorkingSetBytes = 500 * 1024 * 1024
            }
        };

        var entries = AiSessionMatcher.BuildRestoreEntries(sessions);

        Assert.Single(entries);
        Assert.Equal(800.0, entries[0].FreedMemoryMb);
    }

    [Fact]
    public void BuildWindowsTerminalMultiTabArguments_IncludesCwdAndResumeCommands()
    {
        var entries = new List<SavedAiSessionEntry>
        {
            new()
            {
                RuleId = "cli-claude-code",
                DisplayName = "Claude Code CLI",
                RestoreStrategy = RestoreStrategy.TerminalCommand,
                RestoreCommand = "claude --continue",
                WorkingDirectory = @"C:\Work\RepoA"
            },
            new()
            {
                RuleId = "cli-codex",
                DisplayName = "Codex CLI",
                RestoreStrategy = RestoreStrategy.TerminalCommand,
                RestoreCommand = "codex resume --last",
                WorkingDirectory = @"C:\Work\RepoB"
            }
        };

        var wtArgs = AiSessionMatcher.BuildWindowsTerminalMultiTabArguments(entries);

        Assert.Contains("new-tab --title \"Claude Code CLI\" -d \"C:\\Work\\RepoA\"", wtArgs);
        Assert.Contains("claude --continue", wtArgs);
        Assert.Contains(" ; ", wtArgs);
        Assert.Contains("new-tab --title \"Codex CLI\" -d \"C:\\Work\\RepoB\"", wtArgs);
        Assert.Contains("codex resume --last", wtArgs);
    }
}
