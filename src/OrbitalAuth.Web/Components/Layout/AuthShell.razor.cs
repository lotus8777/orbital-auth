using Microsoft.AspNetCore.Components;
using OrbitalAuth.Web.Client;

namespace OrbitalAuth.Web.Components.Layout;

public partial class AuthShell : LayoutComponentBase, IDisposable
{
    [Inject] private OrbitalAppState State { get; set; } = default!;

    protected override void OnInitialized() => State.OnChange += HandleStateChanged;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            await State.EnsureInitializedAsync();
        }
    }

    private void HandleStateChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose()
    {
        State.OnChange -= HandleStateChanged;
        GC.SuppressFinalize(this);
    }
}
