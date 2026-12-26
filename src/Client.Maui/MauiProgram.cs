using Kotiki.Client;

namespace Kotiki.Maui;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp() => MauiApp.CreateBuilder().UseMauiApp<KotikiApplication>().Build();
}

public sealed class KotikiApplication : Application
{
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var nick = Display.Setting("NICK");
        var page = new GamePage();
        var window = new Window(page) { Title = nick.Length == 0 ? Display.Title : $"{Display.Title} — {nick}" };
#if WINDOWS
        window.Width = 520;
        window.Height = 660;
        window.MinimumWidth = 320;
        window.MinimumHeight = 480;
        window.Created += (_, _) =>
        {
            if (window.Handler?.PlatformView is Microsoft.UI.Xaml.Window nativeWindow)
                WinUI.App.ApplyWindowColors(nativeWindow, page, RequestedTheme == AppTheme.Dark);
        };
#endif
        return window;
    }
}
