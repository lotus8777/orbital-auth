using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using OrbitalAuth.Web.Client;

namespace OrbitalAuth.Web.Components.Pages;

public partial class Authorize : IDisposable
{
    [Inject] private OrbitalApiClient Api { get; set; } = default!;
    [Inject] private OrbitalAppState State { get; set; } = default!;
    [Inject] private NavigationManager Nav { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    [SupplyParameterFromQuery(Name = "client_id")] public string? ClientId { get; set; }
    [SupplyParameterFromQuery(Name = "redirect_uri")] public string? RedirectUri { get; set; }
    [SupplyParameterFromQuery(Name = "state")] public string? OAuthState { get; set; }
    [SupplyParameterFromQuery(Name = "scope")] public string? Scope { get; set; }
    [SupplyParameterFromQuery(Name = "auto")] public string? Auto { get; set; }

    private string _clientName = "";
    private string _err = "";
    private bool _busy;
    private string _autoApprovedKey = "";

    protected override void OnInitialized() => State.OnChange += HandleStateChanged;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        await State.EnsureInitializedAsync();

        var cid = ClientId ?? "";
        if (!string.IsNullOrEmpty(cid))
        {
            var res = await Api.GetOAuthClientAsync(cid);
            _clientName = res.Ok && res.Data is not null ? res.Data.Name : cid;
        }

        if (State.User is not null && string.Equals(Auto, "1", StringComparison.Ordinal) && !string.IsNullOrEmpty(cid) && !string.IsNullOrEmpty(RedirectUri))
        {
            var key = $"{cid}|{OAuthState}|{RedirectUri}";
            if (!string.Equals(_autoApprovedKey, key, StringComparison.Ordinal))
            {
                _autoApprovedKey = key;
                await ApproveAsync();
            }
        }
        StateHasChanged();
    }

    private void HandleStateChanged() => _ = InvokeAsync(StateHasChanged);

    private async Task GoToLoginAsync()
    {
        var href = await JS.InvokeAsync<string>("orbitalAuth.getHref");
        Nav.NavigateTo($"/login?return_to={Uri.EscapeDataString(href)}");
    }

    private async Task ApproveAsync()
    {
        _err = "";
        _busy = true;
        try
        {
            var cid = ClientId ?? "";
            var ruri = RedirectUri ?? "";
            var scope = string.IsNullOrEmpty(Scope) ? "openid profile email" : Scope;
            var res = await Api.ApproveOAuthAsync(cid, ruri, scope);
            if (!res.Ok || string.IsNullOrEmpty(res.Data?.Code))
            {
                _err = res.Error ?? (State.Zh ? "授权失败" : "Authorize failed");
                return;
            }
            var sep = ruri.Contains('?', StringComparison.Ordinal) ? "&" : "?";
            var target = $"{ruri}{sep}code={Uri.EscapeDataString(res.Data.Code)}";
            if (!string.IsNullOrEmpty(OAuthState)) target += $"&state={Uri.EscapeDataString(OAuthState)}";
            await JS.InvokeVoidAsync("orbitalAuth.redirect", target);
        }
        finally
        {
            _busy = false;
        }
    }

    public void Dispose()
    {
        State.OnChange -= HandleStateChanged;
        GC.SuppressFinalize(this);
    }
}
