namespace GameModeTool.Core.Models;

public enum HotkeyAction
{
    ToggleOptimize,
    RestoreAiSessions,
    ToggleHudVisibility,
    TakeScreenshot,
    ToggleRecording,
    ToggleClickThrough
}

[Flags]
public enum HotkeyModifiers : uint
{
    None = 0x0000,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Win = 0x0008
}

public sealed class HotkeyBinding
{
    public HotkeyAction Action { get; set; }
    public HotkeyModifiers Modifiers { get; set; }
    public int VirtualKey { get; set; }
    public string KeyName { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;

    public string DisplayGesture
    {
        get
        {
            var parts = new List<string>();
            if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
            if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
            if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
            if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
            if (!string.IsNullOrWhiteSpace(KeyName)) parts.Add(KeyName);
            return parts.Count > 0 ? string.Join(" + ", parts) : "미설정";
        }
    }

    public static string GetActionLabel(HotkeyAction action) => action switch
    {
        HotkeyAction.ToggleOptimize => "게임 최적화 시작 / 해제",
        HotkeyAction.RestoreAiSessions => "AI 세션 일괄 복구",
        HotkeyAction.ToggleHudVisibility => "HUD 표시 / 숨기기",
        HotkeyAction.TakeScreenshot => "즉시 스크린샷 촬영",
        HotkeyAction.ToggleRecording => "영상 녹화 시작 / 중지",
        HotkeyAction.ToggleClickThrough => "HUD 클릭 투과 잠금 토글",
        _ => action.ToString()
    };
}
