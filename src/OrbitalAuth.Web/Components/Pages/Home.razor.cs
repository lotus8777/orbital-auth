using Microsoft.AspNetCore.Components;
using OrbitalAuth.Web.Client;
using OrbitalAuth.Web.Components.Layout;

namespace OrbitalAuth.Web.Components.Pages;

public partial class Home : IDisposable
{
    [Inject] private OrbitalAppState State { get; set; } = default!;
    [Inject] private NavigationManager Nav { get; set; } = default!;

    private PortalShell? _shell;

    protected override void OnInitialized() => State.OnChange += HandleStateChanged;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        await State.EnsureInitializedAsync();
        if (State.User is null)
        {
            Nav.NavigateTo("/login");
        }
    }

    private void HandleStateChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose()
    {
        State.OnChange -= HandleStateChanged;
        GC.SuppressFinalize(this);
    }
}
