using Workbench;
using MudBlazor.Services;
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
builder.Services.AddMudServices(config =>
{
    config.SnackbarConfiguration.PositionClass = MudBlazor.Defaults.Classes.Position.BottomRight;
    config.SnackbarConfiguration.PreventDuplicates = true;
    config.SnackbarConfiguration.ShowCloseIcon = true;
    config.SnackbarConfiguration.VisibleStateDuration = 4000;
    config.SnackbarConfiguration.MaxDisplayedSnackbars = 3;
});
builder.Services.AddNotifications();
builder.Services.AddScoped<EditMode>();
builder.Services.AddSingleton<IAppVersionSource>(new AssemblyVersionSource());
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
var app = builder.Build();
app.UseStaticFiles();
app.MapStaticAssets();
app.UseAntiforgery();
app.MapRazorComponents<Workbench.Host>().AddInteractiveServerRenderMode();
app.Run(Environment.GetEnvironmentVariable("WORKBENCH_URL") ?? "http://127.0.0.1:5287");


