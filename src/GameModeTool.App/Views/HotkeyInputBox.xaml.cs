using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GameModeTool.Core.Models;
using GameModeTool.Core.Services;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfUserControl = System.Windows.Controls.UserControl;

namespace GameModeTool.App.Views;

public partial class HotkeyInputBox : WpfUserControl
{
    public static readonly DependencyProperty BindingDataProperty =
        DependencyProperty.Register(
            nameof(BindingData),
            typeof(HotkeyBinding),
            typeof(HotkeyInputBox),
            new PropertyMetadata(null, OnBindingDataChanged));

    public HotkeyBinding? BindingData
    {
        get => (HotkeyBinding?)GetValue(BindingDataProperty);
        set => SetValue(BindingDataProperty, value);
    }

    public event EventHandler<HotkeyBinding>? HotkeyChanged;

    public HotkeyInputBox()
    {
        InitializeComponent();
    }

    private static void OnBindingDataChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is HotkeyInputBox box)
            box.RefreshDisplay();
    }

    public void RefreshDisplay()
    {
        if (BindingData is null || BindingData.VirtualKey <= 0)
        {
            DisplayText.Text = AppLocalizer.T("Unassigned (click to set)", "미설정 (클릭하여 입력)");
            DisplayText.Foreground = new SolidColorBrush(WpfColor.FromRgb(139, 148, 158));
        }
        else
        {
            DisplayText.Text = BindingData.DisplayGesture;
            DisplayText.Foreground = new SolidColorBrush(WpfColor.FromRgb(56, 189, 248));
        }
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        Focus();
        e.Handled = true;
    }

    private void OnGotFocus(object sender, RoutedEventArgs e)
    {
        BoxBorder.BorderBrush = new SolidColorBrush(WpfColor.FromRgb(56, 189, 248));
        DisplayText.Text = AppLocalizer.T("Press desired shortcut...", "원하는 키 조합을 누르세요...");
        DisplayText.Foreground = new SolidColorBrush(WpfColor.FromRgb(245, 158, 11));
    }

    private void OnLostFocus(object sender, RoutedEventArgs e)
    {
        BoxBorder.BorderBrush = new SolidColorBrush(WpfColor.FromRgb(48, 54, 61));
        RefreshDisplay();
    }

    private void OnPreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        e.Handled = true;
        if (BindingData is null)
            return;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // Ignore standalone modifier keys until the main key is pressed
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return;
        }

        if (key == Key.Escape)
        {
            Keyboard.ClearFocus();
            return;
        }

        var mods = HotkeyModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= HotkeyModifiers.Control;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= HotkeyModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= HotkeyModifiers.Shift;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= HotkeyModifiers.Win;

        // Require at least one modifier unless it's a Function key (F1-F12)
        bool isFunctionKey = key >= Key.F1 && key <= Key.F12;
        if (mods == HotkeyModifiers.None && !isFunctionKey)
        {
            DisplayText.Text = AppLocalizer.T("Requires Ctrl / Alt / Shift or F1-F12", "Ctrl / Alt / Shift 조합 또는 F1~F12 필요");
            return;
        }

        int vk = KeyInterop.VirtualKeyFromKey(key);
        BindingData.Modifiers = mods;
        BindingData.VirtualKey = vk;
        BindingData.KeyName = FormatKeyName(key);
        BindingData.Enabled = true;

        RefreshDisplay();
        HotkeyChanged?.Invoke(this, BindingData);
        Keyboard.ClearFocus();
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        if (BindingData is null) return;
        BindingData.Modifiers = HotkeyModifiers.None;
        BindingData.VirtualKey = 0;
        BindingData.KeyName = string.Empty;
        BindingData.Enabled = false;
        RefreshDisplay();
        HotkeyChanged?.Invoke(this, BindingData);
    }

    private static string FormatKeyName(Key key)
    {
        var str = key.ToString();
        if (str.Length == 2 && str[0] == 'D' && char.IsDigit(str[1]))
            return str[1].ToString();
        return str;
    }
}
