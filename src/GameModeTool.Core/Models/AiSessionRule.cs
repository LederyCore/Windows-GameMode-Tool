namespace GameModeTool.Core.Models;

public enum AiSessionCategory
{
    LocalLlm,
    CliAgent,
    DesktopApp,
    Custom
}

public enum RestoreStrategy
{
    /// <summary>Relaunch the original executable with its captured arguments.</summary>
    Executable,

    /// <summary>Reopen in Windows Terminal / PowerShell inside the captured working directory.</summary>
    TerminalCommand,

    /// <summary>Restart a Windows service or background daemon command.</summary>
    ServiceOrDaemon,

    /// <summary>Run an explicit custom command template.</summary>
    CustomCommand
}

public sealed class AiSessionRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string DisplayName { get; set; } = string.Empty;
    public AiSessionCategory Category { get; set; } = AiSessionCategory.DesktopApp;
    public bool Enabled { get; set; } = true;

    /// <summary>Process names without .exe (case-insensitive), e.g. "ollama", "node", "claude".</summary>
    public List<string> ProcessNames { get; set; } = new();

    /// <summary>
    /// Optional command-line keywords (case-insensitive). If non-empty, at least one keyword must match
    /// the process command line (critical for distinguishing Node/Python-based CLI agents like claude/gemini/codex).
    /// </summary>
    public List<string> CommandLineKeywords { get; set; } = new();

    /// <summary>Optional Windows service name associated with this AI tool (e.g. "Ollama").</summary>
    public string? ServiceName { get; set; }

    public RestoreStrategy RestoreStrategy { get; set; } = RestoreStrategy.Executable;

    /// <summary>
    /// Command executed when restoring a CLI or daemon session.
    /// Supports placeholders: {cwd}, {exe}, {args}.
    /// Examples: "claude --continue", "gemini", "codex resume --last", "ollama serve"
    /// </summary>
    public string? RestoreCommand { get; set; }

    /// <summary>Whether to attempt graceful window close (WM_CLOSE) before forceful termination.</summary>
    public bool GracefulCloseFirst { get; set; } = true;

    /// <summary>Optional note shown in the UI.</summary>
    public string Description { get; set; } = string.Empty;

    public string ProcessNamesSummary => string.Join(", ", ProcessNames);
    public string KeywordsSummary => string.Join(", ", CommandLineKeywords);

    public AiSessionRule Clone() => new()
    {
        Id = Id,
        DisplayName = DisplayName,
        Category = Category,
        Enabled = Enabled,
        ProcessNames = new List<string>(ProcessNames),
        CommandLineKeywords = new List<string>(CommandLineKeywords),
        ServiceName = ServiceName,
        RestoreStrategy = RestoreStrategy,
        RestoreCommand = RestoreCommand,
        GracefulCloseFirst = GracefulCloseFirst,
        Description = Description
    };
}
