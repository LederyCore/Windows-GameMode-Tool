using System.Globalization;
using GameModeTool.Core.Models;
using GameModeTool.Core.Services;
using Xunit;

namespace GameModeTool.Core.Tests;

public class AppLocalizerTests
{
    [Fact]
    public void ResolveLanguage_AutoFollowsSystemCultureAndFallsBackToEnglish()
    {
        Assert.Equal(AppLanguage.Korean, AppLocalizer.ResolveLanguage(AppLanguage.Auto, new CultureInfo("ko-KR")));
        Assert.Equal(AppLanguage.Korean, AppLocalizer.ResolveLanguage(AppLanguage.Auto, new CultureInfo("ko")));
        Assert.Equal(AppLanguage.English, AppLocalizer.ResolveLanguage(AppLanguage.Auto, new CultureInfo("en-US")));
        Assert.Equal(AppLanguage.English, AppLocalizer.ResolveLanguage(AppLanguage.Auto, new CultureInfo("ja-JP")));
        Assert.Equal(AppLanguage.English, AppLocalizer.ResolveLanguage(AppLanguage.Auto, new CultureInfo("de-DE")));
    }

    [Fact]
    public void ResolveLanguage_ManualOverrideTakesPrecedenceOverSystemCulture()
    {
        Assert.Equal(AppLanguage.English, AppLocalizer.ResolveLanguage(AppLanguage.English, new CultureInfo("ko-KR")));
        Assert.Equal(AppLanguage.Korean, AppLocalizer.ResolveLanguage(AppLanguage.Korean, new CultureInfo("en-US")));
    }

    [Fact]
    public void Apply_SwitchesLocalizedStringsAndHotkeyLabels()
    {
        try
        {
            AppLocalizer.Apply(AppLanguage.English);
            Assert.False(AppLocalizer.IsKorean);
            Assert.Equal("en", AppLocalizer.ActiveLanguageCode);
            Assert.Equal("Hello", AppLocalizer.T("Hello", "안녕"));
            Assert.Equal("Take Instant Screenshot", HotkeyBinding.GetActionLabel(HotkeyAction.TakeScreenshot));

            AppLocalizer.Apply(AppLanguage.Korean);
            Assert.True(AppLocalizer.IsKorean);
            Assert.Equal("ko", AppLocalizer.ActiveLanguageCode);
            Assert.Equal("안녕", AppLocalizer.T("Hello", "안녕"));
            Assert.Equal("즉시 스크린샷 촬영", HotkeyBinding.GetActionLabel(HotkeyAction.TakeScreenshot));
        }
        finally
        {
            AppLocalizer.Apply(AppLanguage.Auto);
        }
    }
}
