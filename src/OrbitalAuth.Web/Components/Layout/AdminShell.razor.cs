using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using OrbitalAuth.Web.Client;

namespace OrbitalAuth.Web.Components.Layout;

public partial class AdminShell : LayoutComponentBase, IDisposable
{
    [Inject] private OrbitalAppState State { get; set; } = default!;
    [Inject] private NavigationManager Nav { get; set; } = default!;

    private bool _disposed;

    private string ActiveTab
    {
        get
        {
            var rel = Nav.ToBaseRelativePath(Nav.Uri).Split('?', '#')[0].Trim('/').ToLowerInvariant();
            return rel switch
            {
                "admin/users" => "users",
                "admin/invites" => "invites",
                "admin/clients" => "clients",
                "admin/logs" => "logs",
                _ => "settings",
            };
        }
    }

    protected override void OnInitialized()
    {
        State.OnChange += HandleStateChanged;
        Nav.LocationChanged += HandleLocationChanged;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender || _disposed) return;
        await State.EnsureInitializedAsync();
        if (_disposed) return;
        if (State.User is null)
        {
            Nav.NavigateTo("/login");
            return;
        }
        if (!State.User.IsAdmin)
        {
            Nav.NavigateTo("/");
            return;
        }
        await State.RefreshAdminOverviewAsync();
        if (!_disposed)
        {
            StateHasChanged();
        }
    }

    private void HandleStateChanged()
    {
        if (!_disposed) _ = InvokeAsync(StateHasChanged);
    }

    private void HandleLocationChanged(object? sender, LocationChangedEventArgs e)
    {
        if (!_disposed) _ = InvokeAsync(StateHasChanged);
    }

    public void Dispose()
    {
        _disposed = true;
        State.OnChange -= HandleStateChanged;
        Nav.LocationChanged -= HandleLocationChanged;
        GC.SuppressFinalize(this);
    }
}
