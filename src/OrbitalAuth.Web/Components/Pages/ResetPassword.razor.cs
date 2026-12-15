using Microsoft.AspNetCore.Components;
using OrbitalAuth.Web.Client;

namespace OrbitalAuth.Web.Components.Pages;

public partial class ResetPassword : IDisposable
{
    [Inject] private OrbitalApiClient Api { get; set; } = default!;
    [Inject] private OrbitalAppState State { get; set; } = default!;
    [Inject] private NavigationManager Nav { get; set; } = default!;

    [SupplyParameterFromQuery(Name = "return_to")]
    public string? ReturnTo { get; set; }

    private string _email = "";
    private string _code = "";
    private string _newPassword = "";
    private string _err = "";
    private bool _busy;
    private bool _sendingCode;
    private int _cooldown;
    private CancellationTokenSource? _cooldownCts;

    private string LoginHref => string.IsNullOrEmpty(ReturnTo)
        ? "/login"
        : $"/login?return_to={Uri.EscapeDataString(ReturnTo)}";

    protected override void OnInitialized() => State.OnChange += HandleStateChanged;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender) await State.EnsureInitializedAsync();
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
            var res = await Api.SendEmailCodeAsync(_email.Trim(), "reset");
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

    private async Task HandleResetAsync()
    {
        _err = "";
        _busy = true;
        try
        {
            var res = await Api.ResetPasswordAsync(_email, _code, _newPassword);
            if (!res.Ok)
            {
                _err = res.Error ?? (State.Zh ? "密码重置失败" : "Failed to reset password");
                return;
            }
            _code = "";
            _newPassword = "";
            _ = State.ShowNoticeAsync(State.Zh
                ? $"账号 {res.Data?.Username ?? ""} 密码已重置，请重新登录"
                : "Password reset successful. Please sign in.");
            Nav.NavigateTo(LoginHref);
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
        GC.SuppressFinalize(this);
    }
}
