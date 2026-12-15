using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using OrbitalAuth.Web.Client;

namespace OrbitalAuth.Web.Components.Shared;

public partial class ProfileModals
{
    [Inject] private OrbitalApiClient Api { get; set; } = default!;
    [Inject] private OrbitalAppState State { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    [Parameter] public string? Mode { get; set; }
    [Parameter] public EventCallback OnClose { get; set; }

    private string _profName = "";
    private string _profEmail = "";
    private string _oldPw = "";
    private string _newPw = "";
    private string _modalErr = "";
    private bool _modalBusy;
    private string? _lastMode;

    protected override async Task OnParametersSetAsync()
    {
        if (!string.Equals(Mode, _lastMode, StringComparison.Ordinal))
        {
            _lastMode = Mode;
            _modalErr = "";
            _modalBusy = false;
            if (string.Equals(Mode, "editProfile", StringComparison.Ordinal) && State.User is { } u)
            {
                _profName = string.IsNullOrEmpty(u.DisplayName) ? u.Username : u.DisplayName;
                _profEmail = u.Email;
            }
            else if (string.Equals(Mode, "changePassword", StringComparison.Ordinal))
            {
                _oldPw = "";
                _newPw = "";
            }
            await JS.InvokeVoidAsync("orbitalAuth.setModalOpen", !string.IsNullOrEmpty(Mode));
        }
    }

    private async Task CloseAsync()
    {
        await JS.InvokeVoidAsync("orbitalAuth.setModalOpen", false);
        await OnClose.InvokeAsync();
    }

    private async Task SubmitEditProfileAsync()
    {
        _modalErr = "";
        _modalBusy = true;
        try
        {
            var res = await Api.UpdateProfileAsync(_profName, _profEmail);
            if (!res.Ok || res.Data?.User is null)
            {
                _modalErr = res.Error ?? (State.Zh ? "保存资料失败" : "Failed to update profile");
                return;
            }
            State.ApplyUser(res.Data.User);
            await CloseAsync();
            _ = State.ShowNoticeAsync(State.Zh ? "个人资料已更新" : "Profile updated");
        }
        finally
        {
            _modalBusy = false;
        }
    }

    private async Task SubmitChangePasswordAsync()
    {
        _modalErr = "";
        _modalBusy = true;
        try
        {
            var res = await Api.ChangePasswordAsync(_oldPw, _newPw);
            if (!res.Ok)
            {
                _modalErr = res.Error ?? (State.Zh ? "修改密码失败" : "Failed to update password");
                return;
            }
            await CloseAsync();
            _ = State.ShowNoticeAsync(State.Zh ? "密码已修改" : "Password updated");
        }
        finally
        {
            _modalBusy = false;
        }
    }
}
