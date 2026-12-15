using Microsoft.AspNetCore.Components;
using OrbitalAuth.Web.Client;
using OrbitalAuth.Web.Services;

namespace OrbitalAuth.Web.Components.Layout;

public partial class PortalShell : IDisposable
{
    [Inject] private OrbitalAppState State { get; set; } = default!;

    [Parameter] public bool IsAdminRoute { get; set; }
    [Parameter] public string ActiveAdminTab { get; set; } = "settings";
    [Parameter] public AdminOverview? Overview { get; set; }
    [Parameter] public RenderFragment? HeroContent { get; set; }
    [Parameter] public RenderFragment? ChildContent { get; set; }

    private AdminOverview? EffectiveOverview => Overview ?? State.AdminOverview;

    private bool _userMenuOpen;
    private string? _profileModal;

    protected override void OnInitialized() => State.OnChange += HandleStateChanged;

    private void HandleStateChanged() => _ = InvokeAsync(StateHasChanged);

    public void OpenEditProfile() => _profileModal = "editProfile";

    public void OpenChangePassword() => _profileModal = "changePassword";

    public void Dispose()
    {
        State.OnChange -= HandleStateChanged;
        GC.SuppressFinalize(this);
    }
}
