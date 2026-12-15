using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace OrbitalAuth.Web.Components.Shared;

public partial class BsModal
{
    [Parameter] public bool Show { get; set; }
    [Parameter] public string Title { get; set; } = "";
    [Parameter] public string? Icon { get; set; }
    [Parameter] public string? Size { get; set; }
    [Parameter] public EventCallback OnClose { get; set; }
    [Parameter] public RenderFragment? ChildContent { get; set; }
    [Parameter] public RenderFragment? Footer { get; set; }

    private string SizeClass => string.Equals(Size, "sm", StringComparison.Ordinal) ? "modal-sm" : string.Equals(Size, "lg", StringComparison.Ordinal) ? "modal-lg" : "";

    private Task HandleBackdropClick() => OnClose.InvokeAsync();

    private Task HandleKeyDown(KeyboardEventArgs e) =>
        string.Equals(e.Key, "Escape", StringComparison.Ordinal) ? OnClose.InvokeAsync() : Task.CompletedTask;
}
