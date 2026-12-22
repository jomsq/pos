using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging;

namespace Desktop.Components;

/// <summary>
/// Wraps the whole counter UI. In a BlazorWebView an exception in a component on screen goes straight to the
/// WebView's "Something went wrong" bar and is never logged, so an installed counter fails without a trace.
/// This catches it, writes the full exception to the counter log, and offers a Reload that restarts the UI.
/// </summary>
public sealed class LoggingErrorBoundary : ErrorBoundaryBase
{
    [Inject] private ILogger<LoggingErrorBoundary> Logger { get; set; } = default!;

    [Inject] private NavigationManager Nav { get; set; } = default!;

    protected override Task OnErrorAsync(Exception exception)
    {
        Logger.LogError(exception, "Unhandled exception in the counter UI at {Path}", Nav.ToBaseRelativePath(Nav.Uri));
        return Task.CompletedTask;
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (CurrentException is null)
        {
            builder.AddContent(0, ChildContent);
            return;
        }

        builder.OpenElement(1, "div");
        builder.AddAttribute(2, "class", "state full");
        builder.AddAttribute(3, "role", "alert");
        builder.OpenElement(4, "span");
        builder.AddAttribute(5, "class", "state-title");
        builder.AddContent(6, "Something went wrong");
        builder.CloseElement();
        builder.OpenElement(7, "span");
        builder.AddAttribute(8, "class", "state-body");
        builder.AddContent(9, "The details were saved to the counter log.");
        builder.CloseElement();
        builder.OpenElement(10, "button");
        builder.AddAttribute(11, "type", "button");
        builder.AddAttribute(12, "class", "btn btn-md btn-primary");
        builder.AddAttribute(13, "onclick", EventCallback.Factory.Create<MouseEventArgs>(this, Reload));
        builder.AddContent(14, "Reload");
        builder.CloseElement();
        builder.CloseElement();
    }

    private void Reload()
    {
        Recover();
        Nav.NavigateTo("/", forceLoad: true);
    }
}
