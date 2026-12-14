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

    private string SizeClass => Size == "sm" ? "modal-sm" : Size == "lg" ? "modal-lg" : "";

    private Task HandleBackdropClick() => OnClose.InvokeAsync();

    private Task HandleKeyDown(KeyboardEventArgs e) =>
        e.Key == "Escape" ? OnClose.InvokeAsync() : Task.CompletedTask;
}
