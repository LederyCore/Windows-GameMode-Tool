# Windows GameMode HUD (`GameModeHUD.exe`)

A lightweight, **anti-cheat-safe** floating gaming HUD and AI workload manager for **Windows 10 / 11**.

With one click (or a global hotkey), **Windows GameMode HUD** snapshots and gracefully stops all running AI workloads — local LLMs, CLI coding agents, and desktop AI apps — to free up **RAM, VRAM, and CPU** for your game. When you finish playing, one click restores every AI session back into its **exact original working directory and resume command**.

---

## Key Features

### 1. One-Click Game Optimization & AI Session Suspend / Restore
- **Local LLM & Generative AI Servers**: Automatically detects and manages **Ollama** (`ollama`, `ollama_llama_server`, `Ollama` Windows service), **LM Studio**, `llama.cpp`, **ComfyUI**, **Stable Diffusion WebUI**, **KoboldCpp**, **Jan AI**, and **vLLM / Open WebUI**.
- **Smart CLI AI Agent Snapshot & Multi-Tab Restore**:
  - **Claude Code CLI** (`claude --continue`)
  - **Gemini CLI** (`gemini`)
  - **Codex CLI** (`codex resume --last`)
  - **Aider / OpenCode CLI**
  - Reads each matched CLI agent's actual **Current Working Directory (CWD)** from its Win32 PEB before closing, stores a snapshot in `%LocalAppData%\GameModeTool\sessions_snapshot.json`, and reopens all sessions together in **Windows Terminal (`wt.exe`) multi-tab** mode on restore.
- **Desktop AI Apps**: Automatically groups multi-process Electron apps (**Claude Desktop**, **ChatGPT Desktop**, **Antigravity**, **Cursor**, **Windsurf**, **Perplexity**, etc.), sums their RAM usage, and relaunches each app cleanly without duplicates.
- **Windows System Game Optimization**:
  - Enables native **Windows Game Mode** (`AutoGameModeEnabled`).
  - Automatically switches to the **High Performance** or **Ultimate Performance** power plan, then restores your previous power plan afterward.
  - Trims background process Working Set memory while explicitly excluding active games and anti-cheat services.
  - Optional **Auto-Detect Game Launch / Exit**: Automatically optimize when watched games start and restore your AI sessions when they exit.

### 2. Anti-Cheat-Safe Always-On-Top HUD & Real-Time In-Game FPS
- **100% Anti-Cheat Safe (Zero Injection)**:
  - Uses a pure Win32 `WS_EX_TOPMOST | WS_EX_NOACTIVATE` overlay with out-of-process `SetWinEventHook` (`WINEVENT_OUTOFCONTEXT`) foreground tracking and `MA_NOACTIVATE` click handling — **no DirectX/Vulkan DLL injection**, **no kernel driver**, and **no reading game memory**.
  - Clicking HUD buttons never steals focus from or minimizes your game.
  - Compatible with modern anti-cheats (Vanguard, Easy Anti-Cheat, BattlEye, FACEIT, nProtect GameGuard, XIGNCODE, etc.).
  - *Display mode note:* Works seamlessly over **DirectX 12** and **Borderless Fullscreen / Windowed Fullscreen** games. Legacy DX9–11 *True Exclusive Fullscreen* bypasses Windows DWM by OS design, so Borderless Fullscreen is recommended for overlay visibility.
- **3-Tier Real-Time In-Game FPS Engine**:
  1. **Windows ETW PresentMon Engine** (`Microsoft-Windows-DXGI`, `D3D9`, `DxgKrnl`): Exact per-process Present FPS and frame time (`ms`) across DX9/10/11/12, Vulkan, OpenGL, uncapped frame rates above monitor refresh rate, and exclusive fullscreen. Automatically activates when launched as **Administrator** (a one-click *Restart as Administrator* button is included in the Dashboard) or for members of `Performance Log Users`.
  2. **DXGI Desktop Duplication Output Frame Counter** *(No Admin Required)*: Automatically tracks whichever monitor hosts your foreground game and reads `LastPresentTime` / `AccumulatedFrames` with zero GPU texture readback.
  3. **DWM Composition Timing Fallback**: Automatic fallback for RDP or headless sessions.
- **Jitter-Free Fixed-Width Layout**: Status, FPS/ms, CPU, RAM, NVIDIA GPU usage/temp, and AI session counters use fixed-width monospace slots so HUD action buttons never shift as digit counts change.
- **Flexible Overlay Controls**: Drag anywhere across monitors with magnetic edge snapping, toggle **Expanded ↔ Compact Mini-Pill** mode, adjust live opacity (`30%–100%`), toggle **Click-Through Lock**, or exit completely (`⏻`) including tray/background processes.
- **Automatic Language Detection (English / Korean)**: Automatically matches your Windows system UI language (English by default globally, Korean on `ko-KR` systems) and supports instant live switching (`Auto` / `English` / `한국어`) in **HUD & Hotkeys** settings without restarting.

### 3. Discord Optimization & Webhook Screenshot Sharing
- **Configurable Discord Game Mode Behavior**:
  - *Keep Running* (no changes)
  - *Low-Priority + RAM Trim* (keeps voice chat running smoothly while lowering Discord priority to `BelowNormal` and trimming memory)
  - *Close & Auto-Restore* (closes Discord during gaming and relaunches it on restore)
- **Optional Discord Webhook Upload**: Automatically share captured screenshots to a Discord channel via your own Webhook URL.

### 4. Instant Screenshots & GPU-Accelerated Video Recording (FFmpeg)
- **Instant Screenshots**: Capture the primary monitor, all monitors, or active window as PNG/JPG, auto-copy to clipboard, and optionally auto-hide the HUD during capture.
- **GPU-Accelerated Video Recording**:
  - Multi-monitor target selector (`Monitor 1`, `Monitor 2`, or all displays).
  - Auto-selects the best available hardware encoder: `h264_nvenc` (NVIDIA) → `h264_amf` (AMD) → `h264_qsv` (Intel) → `libx264` (CPU).
  - Supports `gdigrab` and `ddagrab`, 30/60/120 FPS, quality presets, and DirectShow audio capture.
  - **Built-in One-Click FFmpeg Downloader** (no `winget` required): Automatically downloads and configures `%LocalAppData%\GameModeTool\bin\ffmpeg.exe` from the Dashboard.

### 5. Global Hotkeys (Fully Customizable)
All hotkeys work globally inside games and can be rebound in the Control Center (`HUD & Hotkeys` tab).

| Action | Default Hotkey |
|---|---|
| Toggle / Run Game Optimization | `Ctrl + Alt + G` |
| Restore All Saved AI Sessions | `Ctrl + Alt + R` |
| Show / Hide Floating HUD | `Ctrl + Alt + H` |
| Take Instant Screenshot | `Ctrl + Alt + S` |
| Start / Stop Video Recording | `Ctrl + Alt + V` |
| Toggle HUD Click-Through Lock | `Ctrl + Alt + L` |

---

## Download & Quick Start

### Option 1: Download Prebuilt Binary (Recommended)
1. Go to the [**Releases**](https://github.com/LederyCore/Windows-GameMode-Tool/releases) page and download the latest **`GameModeHUD.exe`** (or `GameModeHUD-win-x64.zip`).
2. Run `GameModeHUD.exe` directly — it is a **self-contained single-file executable** (no `.NET` runtime installation required).
3. If Windows SmartScreen warns about an unsigned publisher on first launch:
   - Right-click `GameModeHUD.exe` → **Properties** → check **Unblock** → **Apply**, or
   - Click **More info** → **Run anyway**.
   - *(Maintainers with an Authenticode `.pfx` certificate can configure `SIGNING_CERT_BASE64` and `SIGNING_CERT_PASSWORD` in GitHub Actions Secrets for automatic code signing.)*

### Option 2: Build from Source
Requirements: Windows 10/11 and [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

```powershell
# Run unit tests
dotnet test tests/GameModeTool.Core.Tests/GameModeTool.Core.Tests.csproj -c Release

# Publish self-contained single-file Windows executable
dotnet publish src/GameModeTool.App/GameModeTool.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -o publish/win-x64
```

---

## Privacy & Security

- **100% Local & Offline-First**: No telemetry, no analytics, and no external servers are contacted during normal operation.
- **External Network Requests Only When You Trigger Them**:
  - One-click FFmpeg download fetches official public builds from `gyan.dev` / `BtbN/FFmpeg-Builds`.
  - Discord Webhook upload only posts to a Webhook URL you explicitly enter in settings.
- **Local Configuration Only**: All settings and session snapshots stay strictly on your machine under `%LocalAppData%\GameModeTool\`.
- **Zero Game Tampering**: Never injects DLLs into games, never hooks graphics APIs, and never opens `PROCESS_VM_READ` handles on game or anti-cheat processes.

---

## Project Structure

```text
├── .github/workflows/build-windows.yml   # Windows single-file .exe CI build & GitHub Release workflow
├── GameModeTool.sln
├── src/
│   ├── GameModeTool.Core/                # AI session matching, presets, HUD formatters, FPS window, FFmpeg builder, JSON stores
│   └── GameModeTool.App/                 # .NET 8 WPF floating HUD, Control Center, Win32/ETW/DXGI/PEB/capture services
└── tests/
    └── GameModeTool.Core.Tests/          # xUnit unit tests for core logic
```

---

## License

Copyright (c) 2026 LederyCore. All rights reserved.
