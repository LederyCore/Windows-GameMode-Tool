using GameModeTool.Core.Models;

namespace GameModeTool.Core.Services;

public static class DefaultRulesProvider
{
    public static List<AiSessionRule> CreateDefaultRules() => new()
    {
        // --- Local LLM Servers & Tools ---
        new AiSessionRule
        {
            Id = "local-ollama",
            DisplayName = AppLocalizer.T("Ollama (Local LLM)", "Ollama (로컬 LLM)"),
            Category = AiSessionCategory.LocalLlm,
            ProcessNames = new() { "ollama", "ollama app", "ollama_llama_server" },
            ServiceName = "Ollama",
            RestoreStrategy = RestoreStrategy.ServiceOrDaemon,
            RestoreCommand = "ollama serve",
            GracefulCloseFirst = true,
            Description = AppLocalizer.T("Stop/restart Ollama background server and model runner processes", "Ollama 백그라운드 서버 및 모델 러너 프로세스 종료/재시작")
        },
        new AiSessionRule
        {
            Id = "local-lmstudio",
            DisplayName = "LM Studio",
            Category = AiSessionCategory.LocalLlm,
            ProcessNames = new() { "LM Studio", "lms" },
            RestoreStrategy = RestoreStrategy.Executable,
            GracefulCloseFirst = true,
            Description = AppLocalizer.T("LM Studio desktop app and local inference server", "LM Studio 데스크톱 및 로컬 추론 서버")
        },
        new AiSessionRule
        {
            Id = "local-llamacpp",
            DisplayName = "llama.cpp Server",
            Category = AiSessionCategory.LocalLlm,
            ProcessNames = new() { "llama-server", "llama-cli", "server" },
            CommandLineKeywords = new() { "llama", ".gguf" },
            RestoreStrategy = RestoreStrategy.TerminalCommand,
            RestoreCommand = "{exe} {args}",
            GracefulCloseFirst = false,
            Description = AppLocalizer.T("llama.cpp GGUF local LLM server", "llama.cpp 기반 GGUF 로컬 LLM 서버")
        },
        new AiSessionRule
        {
            Id = "local-comfyui",
            DisplayName = "ComfyUI",
            Category = AiSessionCategory.LocalLlm,
            ProcessNames = new() { "python", "pythonw", "ComfyUI" },
            CommandLineKeywords = new() { "ComfyUI", "comfyui", "main.py --listen" },
            RestoreStrategy = RestoreStrategy.TerminalCommand,
            RestoreCommand = "{exe} {args}",
            GracefulCloseFirst = false,
            Description = AppLocalizer.T("ComfyUI image/video generation server (frees VRAM)", "ComfyUI 이미지/비디오 생성 서버 (VRAM 회수)")
        },
        new AiSessionRule
        {
            Id = "local-sd-webui",
            DisplayName = "Stable Diffusion WebUI",
            Category = AiSessionCategory.LocalLlm,
            ProcessNames = new() { "python", "pythonw" },
            CommandLineKeywords = new() { "stable-diffusion-webui", "forge", "webui.py", "launch.py" },
            RestoreStrategy = RestoreStrategy.TerminalCommand,
            RestoreCommand = "{exe} {args}",
            GracefulCloseFirst = false,
            Description = "Automatic1111 / Forge Stable Diffusion WebUI"
        },
        new AiSessionRule
        {
            Id = "local-koboldcpp",
            DisplayName = "KoboldCpp",
            Category = AiSessionCategory.LocalLlm,
            ProcessNames = new() { "koboldcpp" },
            RestoreStrategy = RestoreStrategy.Executable,
            GracefulCloseFirst = true,
            Description = AppLocalizer.T("KoboldCpp local LLM runtime", "KoboldCpp 로컬 LLM 런타임")
        },
        new AiSessionRule
        {
            Id = "local-jan",
            DisplayName = "Jan AI",
            Category = AiSessionCategory.LocalLlm,
            ProcessNames = new() { "Jan" },
            RestoreStrategy = RestoreStrategy.Executable,
            GracefulCloseFirst = true,
            Description = AppLocalizer.T("Jan local AI desktop app", "Jan 로컬 AI 데스크톱 앱")
        },
        new AiSessionRule
        {
            Id = "local-vllm",
            DisplayName = "vLLM / Open WebUI",
            Category = AiSessionCategory.LocalLlm,
            ProcessNames = new() { "python", "vllm", "open-webui" },
            CommandLineKeywords = new() { "vllm", "open_webui", "open-webui" },
            RestoreStrategy = RestoreStrategy.TerminalCommand,
            RestoreCommand = "{exe} {args}",
            GracefulCloseFirst = false,
            Description = AppLocalizer.T("vLLM inference server or Open WebUI", "vLLM 추론 서버 또는 Open WebUI")
        },

        // --- CLI AI Agents ---
        new AiSessionRule
        {
            Id = "cli-claude-code",
            DisplayName = "Claude Code CLI",
            Category = AiSessionCategory.CliAgent,
            ProcessNames = new() { "claude", "node", "bun" },
            CommandLineKeywords = new() { "claude-code", "@anthropic-ai/claude-code", "\\claude", "/claude" },
            RestoreStrategy = RestoreStrategy.TerminalCommand,
            RestoreCommand = "claude --continue",
            GracefulCloseFirst = false,
            Description = AppLocalizer.T("Claude Code terminal session (saves CWD and resumes with --continue)", "Claude Code 터미널 세션 (종료 전 작업 폴더를 저장해 --continue로 복구)")
        },
        new AiSessionRule
        {
            Id = "cli-gemini",
            DisplayName = "Gemini CLI",
            Category = AiSessionCategory.CliAgent,
            ProcessNames = new() { "gemini", "node", "bun" },
            CommandLineKeywords = new() { "gemini-cli", "@google/gemini-cli", "\\gemini", "/gemini" },
            RestoreStrategy = RestoreStrategy.TerminalCommand,
            RestoreCommand = "gemini",
            GracefulCloseFirst = false,
            Description = AppLocalizer.T("Google Gemini CLI session (reopens in original working directory)", "Google Gemini CLI 세션 (작업 폴더에서 터미널 재실행)")
        },
        new AiSessionRule
        {
            Id = "cli-codex",
            DisplayName = "Codex CLI",
            Category = AiSessionCategory.CliAgent,
            ProcessNames = new() { "codex", "node", "bun" },
            CommandLineKeywords = new() { "@openai/codex", "codex-cli", "\\codex", "/codex" },
            RestoreStrategy = RestoreStrategy.TerminalCommand,
            RestoreCommand = "codex resume --last",
            GracefulCloseFirst = false,
            Description = AppLocalizer.T("OpenAI Codex CLI session (resumes last session in working directory)", "OpenAI Codex CLI 세션 (작업 폴더에서 마지막 세션 복구)")
        },
        new AiSessionRule
        {
            Id = "cli-aider",
            DisplayName = "Aider CLI",
            Category = AiSessionCategory.CliAgent,
            ProcessNames = new() { "aider", "python" },
            CommandLineKeywords = new() { "aider" },
            RestoreStrategy = RestoreStrategy.TerminalCommand,
            RestoreCommand = "aider",
            GracefulCloseFirst = false,
            Description = AppLocalizer.T("Aider terminal coding agent", "Aider 터미널 코딩 에이전트")
        },
        new AiSessionRule
        {
            Id = "cli-opencode",
            DisplayName = "OpenCode CLI",
            Category = AiSessionCategory.CliAgent,
            ProcessNames = new() { "opencode", "node", "bun" },
            CommandLineKeywords = new() { "opencode" },
            RestoreStrategy = RestoreStrategy.TerminalCommand,
            RestoreCommand = "opencode",
            GracefulCloseFirst = false,
            Description = AppLocalizer.T("OpenCode terminal AI agent", "OpenCode 터미널 AI 에이전트")
        },

        // --- Desktop AI Apps ---
        new AiSessionRule
        {
            Id = "desktop-claude",
            DisplayName = "Claude Desktop",
            Category = AiSessionCategory.DesktopApp,
            ProcessNames = new() { "Claude" },
            RestoreStrategy = RestoreStrategy.Executable,
            GracefulCloseFirst = true,
            Description = AppLocalizer.T("Anthropic Claude desktop app", "Anthropic Claude 데스크톱 앱")
        },
        new AiSessionRule
        {
            Id = "desktop-chatgpt",
            DisplayName = "ChatGPT Desktop",
            Category = AiSessionCategory.DesktopApp,
            ProcessNames = new() { "ChatGPT" },
            RestoreStrategy = RestoreStrategy.Executable,
            GracefulCloseFirst = true,
            Description = AppLocalizer.T("OpenAI ChatGPT desktop app", "OpenAI ChatGPT 데스크톱 앱")
        },
        new AiSessionRule
        {
            Id = "desktop-antigravity",
            DisplayName = "Antigravity IDE",
            Category = AiSessionCategory.DesktopApp,
            ProcessNames = new() { "Antigravity" },
            RestoreStrategy = RestoreStrategy.Executable,
            GracefulCloseFirst = true,
            Description = AppLocalizer.T("Google Antigravity agentic IDE", "Google Antigravity 에이전트 IDE")
        },
        new AiSessionRule
        {
            Id = "desktop-cursor",
            DisplayName = "Cursor IDE",
            Category = AiSessionCategory.DesktopApp,
            ProcessNames = new() { "Cursor" },
            RestoreStrategy = RestoreStrategy.Executable,
            GracefulCloseFirst = true,
            Description = AppLocalizer.T("Cursor AI code editor", "Cursor AI 코드 에디터")
        },
        new AiSessionRule
        {
            Id = "desktop-windsurf",
            DisplayName = "Windsurf IDE",
            Category = AiSessionCategory.DesktopApp,
            ProcessNames = new() { "Windsurf" },
            RestoreStrategy = RestoreStrategy.Executable,
            GracefulCloseFirst = true,
            Description = AppLocalizer.T("Windsurf AI code editor", "Windsurf AI 코드 에디터")
        },
        new AiSessionRule
        {
            Id = "desktop-perplexity",
            DisplayName = "Perplexity Desktop",
            Category = AiSessionCategory.DesktopApp,
            ProcessNames = new() { "Perplexity" },
            RestoreStrategy = RestoreStrategy.Executable,
            GracefulCloseFirst = true,
            Description = AppLocalizer.T("Perplexity AI desktop app", "Perplexity AI 데스크톱 앱")
        }
    };

    public static List<HotkeyBinding> CreateDefaultHotkeys() => new()
    {
        new HotkeyBinding
        {
            Action = HotkeyAction.ToggleOptimize,
            Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt,
            VirtualKey = 0x47, // G
            KeyName = "G",
            Enabled = true
        },
        new HotkeyBinding
        {
            Action = HotkeyAction.RestoreAiSessions,
            Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt,
            VirtualKey = 0x52, // R
            KeyName = "R",
            Enabled = true
        },
        new HotkeyBinding
        {
            Action = HotkeyAction.ToggleHudVisibility,
            Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt,
            VirtualKey = 0x48, // H
            KeyName = "H",
            Enabled = true
        },
        new HotkeyBinding
        {
            Action = HotkeyAction.TakeScreenshot,
            Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt,
            VirtualKey = 0x53, // S
            KeyName = "S",
            Enabled = true
        },
        new HotkeyBinding
        {
            Action = HotkeyAction.ToggleRecording,
            Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt,
            VirtualKey = 0x56, // V
            KeyName = "V",
            Enabled = true
        },
        new HotkeyBinding
        {
            Action = HotkeyAction.ToggleClickThrough,
            Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt,
            VirtualKey = 0x4C, // L
            KeyName = "L",
            Enabled = true
        }
    };

    public static AppSettings CreateDefaultSettings(string? defaultPicturesDir = null, string? defaultVideosDir = null)
    {
        var pictures = string.IsNullOrWhiteSpace(defaultPicturesDir)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "GameModeHUD", "Screenshots")
            : defaultPicturesDir;

        var videos = string.IsNullOrWhiteSpace(defaultVideosDir)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "GameModeHUD", "Recordings")
            : defaultVideosDir;

        return new AppSettings
        {
            AiRules = CreateDefaultRules(),
            Hotkeys = CreateDefaultHotkeys(),
            Capture = new RecordingOptions
            {
                ScreenshotsDirectory = pictures,
                RecordingsDirectory = videos
            }
        };
    }
}
