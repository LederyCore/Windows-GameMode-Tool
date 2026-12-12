# Windows GameMode HUD (`GameModeHUD.exe`)

게임을 실행할 때 **실행 중인 모든 AI 세션(로컬 LLM, CLI 코딩 에이전트, 데스크톱 AI 앱)을 한 번에 정리**해 RAM·VRAM·CPU를 게임에 몰아주고, 게임이 끝나면 **껐던 AI 세션들을 원래 작업 폴더와 명령 그대로 원클릭 복구**해 주는 **Windows 10/11 전용 플로팅 게이밍 HUD 애플리케이션**입니다.

---

## 주요 기능

### 1. 원클릭 게임 최적화 & AI 세션 일괄 종료 / 복구
- **로컬 LLM 서버 & 생성형 AI 자동 감지**: Ollama (`ollama`, `ollama_llama_server`, `Ollama` Windows 서비스), LM Studio, `llama.cpp`, ComfyUI, Stable Diffusion WebUI, KoboldCpp, Jan AI, vLLM / Open WebUI
- **CLI AI 에이전트 스마트 스냅샷 & 멀티 탭 복구**:
  - **Claude Code CLI** (`claude --continue`)
  - **Gemini CLI** (`gemini`)
  - **Codex CLI** (`codex resume --last`)
  - **Aider / OpenCode CLI**
  - 종료 전 Win32 PEB에서 각 CLI 프로세스의 **실제 현재 작업 디렉터리(CWD)** 를 읽어 `%LocalAppData%\GameModeTool\sessions_snapshot.json`에 저장하고, 복구 시 **Windows Terminal (`wt.exe`) 멀티 탭**으로 한 번에 재실행합니다.
- **데스크톱 AI 앱 자동 정리 & 재실행**: Claude Desktop, ChatGPT Desktop, Antigravity, Cursor, Windsurf, Perplexity 등 (Electron 다중 프로세스 메모리 합산 및 중복 실행 방지).
- **Windows 게임 최적화**:
  - Windows 기본 게임 모드(`AutoGameModeEnabled`) 자동 활성화
  - 전원 관리 옵션 **고성능 / 최고 성능(Ultimate Performance)** 자동 전환 → 복구 시 이전 전원 플랜으로 자동 복원
  - 백그라운드 프로세스 메모리(`EmptyWorkingSet`) 정리
  - 감시 게임 프로세스 우선순위 상승 (`High`)
  - **게임 자동 감지(선택)**: 등록한 게임이 켜지면 자동 최적화, 게임이 꺼지면 AI 세션 자동 복구

### 2. 항상 화면 최상단 플로팅 게이밍 HUD & 실시간 FPS 카운터
- **안티치트 100% 안전**: DirectX/Vulkan DLL 인젝션을 쓰지 않는 순수 Win32 `WS_EX_TOPMOST | WS_EX_NOACTIVATE` 오버레이 + 주기적 최상단 유지 보정 (게임은 **전체 창 모드 / Borderless Fullscreen** 권장).
- **실시간 FPS 카운터**: `dwmapi.dll` DWM 컴포지션 타이밍 기반 무권한·안티치트 안전 FPS & 프레임 타임(`ms`) 배지 (확장 HUD & 미니 필 모드 모두 지원).
- **자유로운 드래그 이동 & 가장자리 자석 스냅**: 어느 모니터/위치로든 드래그 가능하며 좌표 자동 저장.
- **확장 HUD ↔ 미니 필(Compact) 모드** 원클릭 전환, **투명도(30%~100%) 실시간 조절**, **클릭 투과(Click-Through) 잠금**, **앱 완전 종료(`⏻`) 버튼**(트레이/백그라운드 프로세스 포함 즉시 종료).
- 실시간 **CPU / RAM / NVIDIA GPU 사용률·온도 / 실행 중인 AI 세션 수 및 점유 메모리** 표시.

### 3. Discord 최적화 & Webhook 스크린샷 공유
- **최적화 시 Discord 처리 모드 선택**:
  - `유지 (변경 안 함)`
  - `음성 유지 + 저부하 모드`: 음성 통화는 유지하면서 Discord 프로세스 우선순위를 `BelowNormal`로 낮추고 RAM을 정리
  - `완전 종료 후 복구 시 자동 재실행`: 게임 중 Discord를 종료하고 복구 시 자동 재실행
- **Discord Webhook 자동 공유(선택)**: Webhook URL 등록 시 게임 중 촬영한 스크린샷을 지정 Discord 채널로 자동 전송.

### 4. 내장 스크린샷 & GPU 가속 영상 녹화
- **즉시 스크린샷**: 주 모니터 / 전체 모니터 / 활성 창 캡처, PNG/JPG 저장, **클립보드 자동 복사**, 촬영 순간 HUD 자동 숨김 옵션.
- **GPU 하드웨어 가속 영상 녹화 (FFmpeg)**:
  - `h264_nvenc` (NVIDIA) → `h264_amf` (AMD) → `h264_qsv` (Intel) → `libx264` (CPU) 자동 최적 인코더 선택
  - `gdigrab` / `ddagrab` 백엔드, 30/60/120 FPS, 화질 프리셋, DirectShow 오디오 녹음 지원
  - HUD에 실시간 `REC` 상태 및 녹화 시간 타이머 표시
  - **내장 FFmpeg 자동 다운로더 (`winget` 불필요)**: `캡처 & 녹화` 탭에서 버튼 한 번으로 `%LocalAppData%\GameModeTool\bin\ffmpeg.exe` 자동 다운로드 및 설정

### 5. 전역 단축키 (게임 화면 안에서도 즉시 작동)
설정 창에서 원하는 키 조합을 직접 눌러 자유롭게 변경할 수 있습니다.

| 기능 | 기본 단축키 |
|---|---|
| 게임 최적화 시작 / 해제 | `Ctrl + Alt + G` |
| 종료했던 AI 세션 일괄 복구 | `Ctrl + Alt + R` |
| HUD 표시 / 숨기기 | `Ctrl + Alt + H` |
| 즉시 스크린샷 촬영 | `Ctrl + Alt + S` |
| 영상 녹화 시작 / 중지 | `Ctrl + Alt + V` |
| HUD 클릭 투과 잠금 토글 | `Ctrl + Alt + L` |

---

## 다운로드 및 실행 방법

### 방법 1: GitHub Releases에서 바로 다운로드 (권장)
1. 이 저장소의 **Releases** 페이지에서 최신 버전(`v1.0.0` 등)의 **`GameModeHUD.exe`**를 다운로드합니다.
2. 별도 설치나 `.NET` 런타임 설치 없이 바로 실행됩니다.
3. 처음 실행 시 Windows SmartScreen 경고가 표시되는 경우:
   - `GameModeHUD.exe` 우클릭 → **속성** → 하단 **차단 해제(Unblock)** 체크 → **확인** 후 실행하거나,
   - 경고 창에서 **추가 정보** → **실행**을 눌러 주세요.
   - *(유료 코드 서명 인증서 `.pfx`가 있는 경우 GitHub Secrets `SIGNING_CERT_BASE64`, `SIGNING_CERT_PASSWORD`를 등록하면 자동 Authenticode 서명 빌드가 적용됩니다.)*

### 방법 2: Windows 로컬에서 직접 빌드
필요 환경: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

```powershell
# 테스트 실행
dotnet test tests/GameModeTool.Core.Tests/GameModeTool.Core.Tests.csproj -c Release

# 단일 실행 파일(.exe) 빌드
dotnet publish src/GameModeTool.App/GameModeTool.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -o publish/win-x64
```

---

## 프로젝트 구조

```text
├── .github/workflows/build-windows.yml   # Windows 단일 .exe 자동 빌드 & Release CI
├── GameModeTool.sln
├── src/
│   ├── GameModeTool.Core/                # AI 세션 매칭 엔진, 프리셋, FFmpeg 커맨드 빌더, JSON 저장소
│   └── GameModeTool.App/                 # .NET 8 WPF 플로팅 HUD, 제어 센터, Win32/PEB/전원/캡처 서비스
└── tests/
    └── GameModeTool.Core.Tests/          # xUnit 핵심 로직 단위 테스트
```
