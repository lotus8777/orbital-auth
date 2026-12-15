using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using OrbitalAuth.Web.Client;

namespace OrbitalAuth.Web.Components.Pages;

public partial class Login : IDisposable
{
    [Inject] private OrbitalApiClient Api { get; set; } = default!;
    [Inject] private OrbitalAppState State { get; set; } = default!;
    [Inject] private NavigationManager Nav { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    [SupplyParameterFromQuery(Name = "return_to")]
    public string? ReturnTo { get; set; }

    private string _loginId = "";
    private string _password = "";
    private string _captcha = "";
    private string _err = "";
    private bool _busy;
    private long _captchaNonce = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private string RegisterHref => string.IsNullOrEmpty(ReturnTo)
        ? "/register"
        : $"/register?return_to={Uri.EscapeDataString(ReturnTo)}";

    protected override void OnInitialized() => State.OnChange += HandleStateChanged;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        await State.EnsureInitializedAsync();
        if (State.User is not null)
        {
            if (OrbitalAppState.IsAllowedReturnToHost(ReturnTo, out var target))
            {
                await JS.InvokeVoidAsync("orbitalAuth.redirect", target);
                return;
            }
            Nav.NavigateTo("/");
        }
    }

    private void HandleStateChanged() => _ = InvokeAsync(StateHasChanged);

    private void RefreshCaptcha()
    {
        _captcha = "";
        _captchaNonce = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    private async Task HandleLoginAsync()
    {
        _err = "";
        _busy = true;
        try
        {
            var res = await Api.LoginAsync(_loginId, _password, _captcha, ReturnTo ?? "");
            if (!res.Ok)
            {
                _err = res.Error ?? (State.Zh ? "登录失败" : "Login failed");
                RefreshCaptcha();
                return;
            }
            if (!string.IsNullOrEmpty(res.Data?.RedirectUrl))
            {
                await JS.InvokeVoidAsync("orbitalAuth.redirect", res.Data.RedirectUrl);
                return;
            }
            Nav.NavigateTo("/", forceLoad: true);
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
