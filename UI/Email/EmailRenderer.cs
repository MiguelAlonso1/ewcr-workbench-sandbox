using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Workbench;

/// <summary>Renders NotificationEmail.razor to an HTML string with Blazor's HtmlRenderer (no browser, no circuit).</summary>
public sealed class EmailRenderer(IServiceProvider services, ILoggerFactory? loggers = null) : IEmailRenderer
{
    public async Task<string> RenderHtmlAsync(Notification notification, EmailLinks links)
    {
        await using var renderer = new HtmlRenderer(services, loggers ?? NullLoggerFactory.Instance);
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<NotificationEmail>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(NotificationEmail.Notification)] = notification, [nameof(NotificationEmail.Links)] = links }));
            return output.ToHtmlString();
        });
    }
}
