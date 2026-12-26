using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Windows.UI.ViewManagement;

namespace Kotiki.Maui.WinUI;

public partial class App : MauiWinUIApplication
{
    public App() => InitializeComponent();

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    internal static void ApplyWindowColors(Microsoft.UI.Xaml.Window window, ContentPage page, bool isDark)
    {
        if (new AccessibilitySettings().HighContrast)
            return;

        // Mica changes its tint when another window gets focus.
        window.SystemBackdrop = null;
        page.SetAppThemeColor(VisualElement.BackgroundColorProperty, Colors.White, Color.FromArgb("#202020"));

        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            window.ExtendsContentIntoTitleBar = false;
            var titleBar = window.AppWindow.TitleBar;
            var background = isDark ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.WhiteSmoke;
            var foreground = isDark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;

            titleBar.BackgroundColor = background;
            titleBar.InactiveBackgroundColor = background;
            titleBar.ForegroundColor = foreground;
            titleBar.InactiveForegroundColor = foreground;
            titleBar.ButtonBackgroundColor = background;
            titleBar.ButtonInactiveBackgroundColor = background;
            titleBar.ButtonForegroundColor = foreground;
            titleBar.ButtonInactiveForegroundColor = foreground;
        }

        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            const uint borderColorAttribute = 34;
            uint border = isDark ? 0x00484848u : 0x00D4D4D4u;
            var handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
            _ = DwmSetWindowAttribute(handle, borderColorAttribute, in border, sizeof(uint));
        }
    }

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(nint window, uint attribute, in uint value, uint valueSize);
}
