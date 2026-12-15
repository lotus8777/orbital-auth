using Microsoft.AspNetCore.Components;

namespace OrbitalAuth.Web.Components.Pages;

public partial class AdminRedirect
{
    [Inject] private NavigationManager Nav { get; set; } = default!;

    [Parameter] public string? Rest { get; set; }

    [SupplyParameterFromQuery(Name = "tab")]
    public string? TabParam { get; set; }

    protected override void OnParametersSet()
    {
        var normalized = TabParam?.Trim().ToLowerInvariant();
        var target = normalized is "settings" or "users" or "invites" or "clients" or "logs"
            ? normalized
            : "settings";
        Nav.NavigateTo($"/admin/{target}", replace: true);
    }
}
