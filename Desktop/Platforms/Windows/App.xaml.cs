using Microsoft.UI.Windowing;
using MudBlazor.Services;
using Microsoft.AspNetCore.Components.WebView.Maui;

namespace Workbench.WinUI;

public partial class App : MauiWinUIApplication
{
    public App() => InitializeComponent();

    protected override MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder().UseMauiApp<DesktopApplication>();
        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddMudServices(config =>
        {
            config.SnackbarConfiguration.PositionClass = MudBlazor.Defaults.Classes.Position.BottomRight;
            config.SnackbarConfiguration.PreventDuplicates = true;
            config.SnackbarConfiguration.ShowCloseIcon = true;
            config.SnackbarConfiguration.VisibleStateDuration = 4000;
            config.SnackbarConfiguration.MaxDisplayedSnackbars = 3;
        });
        builder.Services.AddSingleton<IExportBridge, SaveExport>();
        builder.Services.AddNotifications();
        builder.Services.AddSingleton<IOutlookMailSender, OutlookMailSender>();
        builder.Services.AddScoped<EditMode>();
        builder.Services.AddSingleton<IAppVersionSource, PackageVersionSource>();
        // Runs SqlLocalDB.exe outside the MSIX container; the Core LocalDB resolver uses it to find and start the instance.
        builder.Services.AddSingleton<ILocalDbTool, LocalDbTool>();
        builder.Services.AddSingleton<IConnectionHealth>(new ResolverConnectionHealth(LocalDbTool.FindStaleVirtualizedCopy, LocalDbTool.Locate));
        builder.Services.AddSingleton<IOutlookProbe, OutlookProbe>();
        var app = builder.Build();
        // Every (localdb)\ connection resolves the instance's current pipe through SqlLocalDB.exe run outside the package, never
        // through SqlClient's in-process LocalDB API (which sees the package's virtualized registration). Production servers are unaffected.
        SqlConnector.LocalDb = new LocalDbResolver((ILocalDbTool)app.Services.GetService(typeof(ILocalDbTool))!,
            new LocalDbResolverOptions { OutsidePackage = true });
        return app;
    }
}

public sealed class DesktopApplication : Microsoft.Maui.Controls.Application
{
    protected override Window CreateWindow(IActivationState? state)
    {
        var view = new BlazorWebView { HostPage = "wwwroot/index.html" };
        // WinUI must forward native file drops to the WebView2 file input.
        view.BlazorWebViewInitialized += (_, args) => args.WebView.AllowDrop = true;
        view.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(Shell) });
        var window = new Window(new ContentPage { Content = view })
        {
            Title = "EWCR Developer Workbench", Width = 1380, Height = 890
        };
        DesktopBridge.Fullscreen = active => window.Dispatcher.Dispatch(() =>
        {
            var native = (Microsoft.UI.Xaml.Window)window.Handler!.PlatformView!;
            native.AppWindow.SetPresenter(active ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
        });
        return window;
    }
}

