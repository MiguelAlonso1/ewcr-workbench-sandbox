using Workbench;
using MudBlazor.Services;
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
builder.Services.AddMudServices();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
var app = builder.Build();
app.UseStaticFiles();
app.MapStaticAssets();
app.UseAntiforgery();
app.MapRazorComponents<Workbench.Host>().AddInteractiveServerRenderMode();
app.Run("http://127.0.0.1:5287");


