using System.Globalization;
using GameModeTool.Core.Models;

namespace GameModeTool.Core.Services;

/// <summary>
/// Lightweight automatic system-language localizer supporting English (default global)
/// and Korean (auto-detected from Windows UI culture or manually overridden in settings).
/// </summary>
public static class AppLocalizer
{
    private static AppLanguage _configuredLanguage = AppLanguage.Auto;
    private static AppLanguage _effectiveLanguage = ResolveLanguage(AppLanguage.Auto, CultureInfo.CurrentUICulture);

    public static AppLanguage ConfiguredLanguage => _configuredLanguage;
    public static AppLanguage EffectiveLanguage => _effectiveLanguage;
    public static bool IsKorean => _effectiveLanguage == AppLanguage.Korean;
    public static string ActiveLanguageCode => IsKorean ? "ko" : "en";

    public static event EventHandler? LanguageChanged;

    public static AppLanguage ResolveLanguage(AppLanguage configured, CultureInfo? systemCulture = null)
    {
        if (configured == AppLanguage.Korean)
            return AppLanguage.Korean;
        if (configured == AppLanguage.English)
            return AppLanguage.English;

        var culture = systemCulture ?? CultureInfo.CurrentUICulture;
        return culture.TwoLetterISOLanguageName.Equals("ko", StringComparison.OrdinalIgnoreCase)
            ? AppLanguage.Korean
            : AppLanguage.English;
    }

    public static void Apply(AppLanguage configured, CultureInfo? systemCulture = null)
    {
        var previous = _effectiveLanguage;
        _configuredLanguage = configured;
        _effectiveLanguage = ResolveLanguage(configured, systemCulture);

        if (previous != _effectiveLanguage)
        {
            LanguageChanged?.Invoke(null, EventArgs.Empty);
        }
    }

    public static string T(string en, string ko) => IsKorean ? ko : en;
}
