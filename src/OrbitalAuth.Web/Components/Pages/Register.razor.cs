using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using OrbitalAuth.Web.Client;

namespace OrbitalAuth.Web.Components.Pages;

public partial class Register : IDisposable
{
    [Inject] private OrbitalApiClient Api { get; set; } = default!;
    [Inject] private OrbitalAppState State { get; set; } = default!;
    [Inject] private NavigationManager Nav { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    [SupplyParameterFromQuery(Name = "invite")]
    public string? InviteParam { get; set; }

    [SupplyParameterFromQuery(Name = "return_to")]
    public string? ReturnTo { get; set; }

    private string _username = "";
    private string _email = "";
    private string _displayName = "";
    private string _password = "";
    private string _inviteCode = "";
    private string _emailCode = "";
    private string _err = "";
    private bool _busy;
    private bool _sendingCode;
    private int _cooldown;
    private CancellationTokenSource? _cooldownCts;
    private readonly CancellationTokenSource _lifetimeCts = new();

    private string LoginHref => string.IsNullOrEmpty(ReturnTo)
        ? "/login"
        : $"/login?return_to={Uri.EscapeDataString(ReturnTo)}";

    protected override void OnInitialized()
    {
        State.OnChange += HandleStateChanged;
        if (!string.IsNullOrEmpty(InviteParam)) _inviteCode = InviteParam;
    }

    protected override void OnParametersSet()
    {
        if (!string.IsNullOrEmpty(InviteParam) && string.IsNullOrEmpty(_inviteCode))
        {
            _inviteCode = InviteParam;
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        await State.EnsureInitializedAsync();
        if (State.User is not null)
        {
            if (OrbitalAppState.IsAllowedReturnToHost(ReturnTo, out var target))
            {
                await JS.InvokeVoidAsync("orbitalAuth.redirect", _lifetimeCts.Token, target);
                return;
            }
            Nav.NavigateTo("/");
        }
    }

    private void HandleStateChanged() => _ = InvokeAsync(StateHasChanged);

    private async Task SendCodeAsync()
    {
        _err = "";
        if (string.IsNullOrWhiteSpace(_email))
        {
            _err = State.Zh ? "请先输入电子邮箱" : "Please enter your email address first";
            return;
        }
        _sendingCode = true;
        try
        {
            var res = await Api.SendEmailCodeAsync(_email.Trim(), "register");
            if (!res.Ok)
            {
                _err = res.Error ?? (State.Zh ? "验证码发送失败" : "Failed to send verification code");
                return;
            }
            _cooldown = 60;
            StartCooldown();
            _ = State.ShowNoticeAsync(State.Zh ? "6 位验证码已发送至邮箱，10 分钟内有效" : "6-digit code sent to your email (valid for 10m)");
        }
        finally
        {
            _sendingCode = false;
        }
    }

    private async Task HandleRegisterAsync()
    {
        _err = "";
        _busy = true;
        try
        {
            var res = await Api.RegisterAsync(_username, _email, _displayName, _password, _inviteCode, _emailCode, ReturnTo ?? "");
            if (!res.Ok)
            {
                _err = res.Error ?? (State.Zh ? "注册失败" : "Registration failed");
                return;
            }
            if (!string.IsNullOrEmpty(res.Data?.RedirectUrl))
            {
                await JS.InvokeVoidAsync("orbitalAuth.redirect", _lifetimeCts.Token, res.Data.RedirectUrl);
                return;
            }
            Nav.NavigateTo("/", forceLoad: true);
        }
        finally
        {
            _busy = false;
        }
    }

    private void StartCooldown()
    {
        _cooldownCts?.Cancel();
        _cooldownCts?.Dispose();
        _cooldownCts = new CancellationTokenSource();
        var token = _cooldownCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
                while (await timer.WaitForNextTickAsync(token))
                {
                    await InvokeAsync(() =>
                    {
                        if (_cooldown > 0) _cooldown--;
                        if (_cooldown == 0) _cooldownCts?.Cancel();
                        StateHasChanged();
                    });
                }
            }
            catch (OperationCanceledException) { }
        }, token);
    }

    public void Dispose()
    {
        State.OnChange -= HandleStateChanged;
        _cooldownCts?.Cancel();
        _cooldownCts?.Dispose();
        _lifetimeCts.Cancel();
        _lifetimeCts.Dispose();
        GC.SuppressFinalize(this);
    }
}
