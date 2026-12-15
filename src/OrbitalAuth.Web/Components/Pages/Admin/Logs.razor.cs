using Microsoft.AspNetCore.Components;
using OrbitalAuth.Web.Client;

namespace OrbitalAuth.Web.Components.Pages.Admin;

public partial class Logs : IDisposable
{
    [Inject] private OrbitalAppState State { get; set; } = default!;

    private bool _disposed;

    protected override void OnInitialized() => State.OnChange += HandleStateChanged;

    private void HandleStateChanged()
    {
        if (!_disposed) _ = InvokeAsync(StateHasChanged);
    }

    public void Dispose()
    {
        _disposed = true;
        State.OnChange -= HandleStateChanged;
        GC.SuppressFinalize(this);
    }
}
