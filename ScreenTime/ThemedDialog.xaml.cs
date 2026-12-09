using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shell;

namespace ScreenTime;

public partial class ThemedDialog : Window
{
    public enum DialogTone { Info, Warning, Danger }

    private bool _confirmed;

    private ThemedDialog(Window? owner, string title, string message, DialogTone tone,
        bool showCancel, string confirmText, string cancelText, bool defaultToCancel)
    {
        InitializeComponent();
        if (owner != null && owner.IsVisible)
        {
            Owner = owner;
            FontFamily = owner.FontFamily;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
        CancelButton.Content = cancelText;
        CancelButton.Visibility = showCancel ? Visibility.Visible : Visibility.Collapsed;

        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            WindowChrome.GetWindowChrome(this).GlassFrameThickness = new Thickness(1);
            SourceInitialized += (_, _) =>
            {
                int pref = 2;
                DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref pref, sizeof(int));
            };
        }

        ThemeManager.Apply(this, ThemeManager.IsDark);

        switch (tone)
        {
            case DialogTone.Danger:
                BadgeCircle.Background = ThemeManager.GetBrush("StatusWarningBackground");
                BadgeGlyph.Foreground = ThemeManager.GetBrush("Danger");
                BadgeGlyph.Text = "\uE7BA";
                ConfirmButton.Background = ThemeManager.GetBrush("Danger");
                break;
            case DialogTone.Warning:
                BadgeCircle.Background = ThemeManager.GetBrush("StatusWarningBackground");
                BadgeGlyph.Foreground = ThemeManager.GetBrush("StatusWarning");
                BadgeGlyph.Text = "\uE7BA";
                break;
            default:
                BadgeCircle.Background = ThemeManager.GetBrush("AccentSoft");
                BadgeGlyph.Foreground = ThemeManager.GetBrush("Accent");
                BadgeGlyph.Text = "\uE946";
                break;
        }

        Loaded += (_, _) =>
        {
            if (showCancel && defaultToCancel) CancelButton.Focus();
            else ConfirmButton.Focus();
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                _confirmed = false;
                Close();
            }
        };
    }

    public static void ShowInfo(Window? owner, string title, string message, string? okText = null)
    {
        var dialog = new ThemedDialog(owner, title, message, DialogTone.Info, false,
            okText ?? LocalizationManager.Get("Dialog_Ok"), "", false);
        dialog.ShowDialog();
    }

    public static void ShowWarning(Window? owner, string title, string message, string? okText = null)
    {
        var dialog = new ThemedDialog(owner, title, message, DialogTone.Warning, false,
            okText ?? LocalizationManager.Get("Dialog_Ok"), "", false);
        dialog.ShowDialog();
    }

    public static bool Confirm(Window? owner, string title, string message,
        string? confirmText = null, string? cancelText = null, bool danger = false, bool defaultToCancel = true)
    {
        var dialog = new ThemedDialog(owner, title, message,
            danger ? DialogTone.Danger : DialogTone.Warning,
            true,
            confirmText ?? LocalizationManager.Get("Dialog_Confirm"),
            cancelText ?? LocalizationManager.Get("Dialog_Cancel"),
            defaultToCancel);
        dialog.ShowDialog();
        return dialog._confirmed;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        _confirmed = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _confirmed = false;
        Close();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
