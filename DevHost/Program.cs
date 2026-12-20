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
// Dev-only: WORKBENCH_FAKE_LOCALDB=running|stopped|missing|toolmissing|failed makes Diagnostics show a pretend LocalDB instance
// (set WORKBENCH_FAKE_STALE_COPY=<path> to also show the stale-package-copy warning). It never touches a real instance and is not read by Desktop.
if (Environment.GetEnvironmentVariable("WORKBENCH_FAKE_LOCALDB") is { Length: > 0 } fake && Enum.TryParse<LocalDbState>(fake, true, out var fakeState))
    builder.Services.AddSingleton<IConnectionHealth>(new FakeLocalDbHealth(fakeState, Environment.GetEnvironmentVariable("WORKBENCH_FAKE_STALE_COPY")));
else
    builder.Services.AddSingleton<IConnectionHealth, NoConnectionHealth>();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
var app = builder.Build();
app.UseStaticFiles();
app.MapStaticAssets();
app.UseAntiforgery();
app.MapRazorComponents<Workbench.Host>().AddInteractiveServerRenderMode();
app.Run(Environment.GetEnvironmentVariable("WORKBENCH_URL") ?? "http://127.0.0.1:5287");



sealed class FakeLocalDbHealth(LocalDbState state, string? stale) : IConnectionHealth
{
    private int attempts;
    public LocalDbStatus? LocalDb { get; private set; } = Make(state, 1);
    public string? StaleCopyPath => string.IsNullOrWhiteSpace(stale) ? null : stale;
    public Task<LocalDbStatus?> CheckAsync(CancellationToken token) => Task.FromResult<LocalDbStatus?>(LocalDb = Make(state, ++attempts + 1));
    private static LocalDbStatus Make(LocalDbState state, int attempts) => new("MSSQLLocalDB", state,
        state == LocalDbState.Running ? @"np:\\.\pipe\LOCALDB#FAKE0000\tsql\query" : null,
        state is LocalDbState.Running or LocalDbState.Stopped ? "17.0.1000.7" : null, true, attempts, DateTime.UtcNow,
        state == LocalDbState.Running ? null : $"Pretend instance is {state}.",
        state == LocalDbState.Running ? null : "This is simulated by WORKBENCH_FAKE_LOCALDB; nothing was started or stopped.");
}
