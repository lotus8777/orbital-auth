using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using OrbitalAuth.Web.Client;
using OrbitalAuth.Web.Services;

namespace OrbitalAuth.Web.Components.Pages;

public partial class Admin : IDisposable
{
    [Inject] private OrbitalApiClient Api { get; set; } = default!;
    [Inject] private OrbitalAppState State { get; set; } = default!;
    [Inject] private NavigationManager Nav { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    [SupplyParameterFromQuery(Name = "tab")]
    public string? TabParam { get; set; }

    private string ActiveTab => TabParam is "settings" or "users" or "invites" or "clients" or "logs"
        ? TabParam
        : "settings";

    private AdminOverview? _overview;
    private string _copiedKey = "";

    private string? _modal;
    private string _modalErr = "";
    private bool _modalBusy;

    private string _setSiteTitle = "";
    private string _setSiteSubtitle = "";
    private string _setRegMode = "invite";
    private bool _setReqEmailVerify = true;

    private string _testEmailTo = "";
    private UserDto? _editUserTarget;
    private string _editUserRole = "user";
    private string _editUserStatus = "active";

    private string _inviteNote = "";
    private int _inviteUses = 1;
    private int _inviteHours = 168;

    private string _clientName = "";
    private string _clientRedirect = "";

    private string _delKind = "";
    private string _delId = "";
    private string _delLabel = "";

    protected override void OnInitialized() => State.OnChange += HandleStateChanged;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        await State.EnsureInitializedAsync();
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
        await RefreshOverviewAsync();
        StateHasChanged();
    }

    private void HandleStateChanged() => InvokeAsync(StateHasChanged);

    private async Task RefreshOverviewAsync()
    {
        var res = await Api.GetAdminOverviewAsync();
        if (res.Ok && res.Data is not null)
        {
            _overview = res.Data;
        }
    }

    private async Task CopyTextAsync(string key, string value)
    {
        await JS.InvokeVoidAsync("orbitalAuth.copyText", value);
        _copiedKey = key;
        StateHasChanged();
        await Task.Delay(1800);
        if (_copiedKey == key)
        {
            _copiedKey = "";
            StateHasChanged();
        }
    }

    private async Task OpenModalAsync(string name)
    {
        _modalErr = "";
        _modal = name;
        await JS.InvokeVoidAsync("orbitalAuth.setModalOpen", true);
    }

    private async Task CloseModalAsync()
    {
        _modal = null;
        _modalErr = "";
        _modalBusy = false;
        await JS.InvokeVoidAsync("orbitalAuth.setModalOpen", false);
    }

    private Task OpenEditSettingsModalAsync()
    {
        if (_overview is null) return Task.CompletedTask;
        _setSiteTitle = _overview.Config.SiteTitle;
        _setSiteSubtitle = _overview.Config.SiteSubtitle;
        _setRegMode = _overview.Config.RegistrationMode;
        _setReqEmailVerify = _overview.Config.RequireEmailVerify;
        return OpenModalAsync("editSettings");
    }

    private Task OpenTestEmailModalAsync()
    {
        _testEmailTo = State.User?.Email ?? "hi@1x2y.uk";
        return OpenModalAsync("testEmail");
    }

    private Task OpenEditUserModalAsync(UserDto target)
    {
        _editUserTarget = target;
        _editUserRole = target.Role;
        _editUserStatus = target.Status;
        return OpenModalAsync("editUser");
    }

    private Task OpenCreateInviteModalAsync()
    {
        _inviteNote = "";
        _inviteUses = 1;
        _inviteHours = 168;
        return OpenModalAsync("createInvite");
    }

    private Task OpenCreateClientModalAsync()
    {
        _clientName = "";
        _clientRedirect = "";
        return OpenModalAsync("createClient");
    }

    private Task OpenDeleteUserAsync(UserDto u) =>
        OpenConfirmDeleteAsync("user", u.Id.ToString(), $"@{u.Username}");

    private Task OpenConfirmDeleteAsync(string kind, string id, string label)
    {
        _delKind = kind;
        _delId = id;
        _delLabel = label;
        return OpenModalAsync("confirmDelete");
    }

    private async Task SubmitEditSettingsAsync()
    {
        _modalErr = "";
        _modalBusy = true;
        try
        {
            var res = await Api.UpdateSettingsAsync(_setSiteTitle, _setSiteSubtitle, _setRegMode, _setReqEmailVerify);
            if (!res.Ok || res.Data is null)
            {
                _modalErr = res.Error ?? (State.Zh ? "保存设置失败" : "Failed to save settings");
                return;
            }
            State.ApplyConfig(res.Data);
            await JS.InvokeVoidAsync("orbitalAuth.setTitle", $"{res.Data.SiteTitle} · {res.Data.SiteSubtitle}");
            await RefreshOverviewAsync();
            await CloseModalAsync();
            _ = State.ShowNoticeAsync(State.Zh ? "全局配置已保存" : "Settings updated");
        }
        finally
        {
            _modalBusy = false;
        }
    }

    private async Task SubmitTestEmailAsync()
    {
        _modalErr = "";
        _modalBusy = true;
        try
        {
            var res = await Api.SendTestEmailAsync(_testEmailTo.Trim());
            if (!res.Ok)
            {
                _modalErr = res.Error ?? (State.Zh ? "测试邮件发送失败" : "Failed to send test email");
                return;
            }
            await CloseModalAsync();
            var to = res.Data?.To ?? _testEmailTo.Trim();
            var id = string.IsNullOrEmpty(res.Data?.Id) ? "-" : res.Data.Id;
            _ = State.ShowNoticeAsync(State.Zh
                ? $"测试邮件已发送至 {to} (ID: {id})"
                : $"Test email sent to {to} ({id})");
        }
        finally
        {
            _modalBusy = false;
        }
    }

    private async Task SubmitEditUserAsync()
    {
        if (_editUserTarget is null) return;
        _modalErr = "";
        _modalBusy = true;
        try
        {
            var res = await Api.UpdateUserAdminAsync(_editUserTarget.Id, _editUserRole, _editUserStatus);
            if (!res.Ok)
            {
                _modalErr = res.Error ?? (State.Zh ? "更新用户失败" : "Failed to update user");
                return;
            }
            var uname = _editUserTarget.Username;
            await RefreshOverviewAsync();
            await CloseModalAsync();
            _ = State.ShowNoticeAsync(State.Zh ? $"已更新用户 @{uname}" : $"Updated @{uname}");
        }
        finally
        {
            _modalBusy = false;
        }
    }

    private async Task SubmitCreateInviteAsync()
    {
        _modalErr = "";
        _modalBusy = true;
        try
        {
            var res = await Api.CreateInviteAsync(_inviteNote, _inviteUses, _inviteHours);
            if (!res.Ok || res.Data is null)
            {
                _modalErr = res.Error ?? (State.Zh ? "创建邀请码失败" : "Failed to create invite");
                return;
            }
            await RefreshOverviewAsync();
            await CloseModalAsync();
            _ = State.ShowNoticeAsync(State.Zh ? $"已生成邀请码 {res.Data.Code}" : $"Invite created: {res.Data.Code}");
        }
        finally
        {
            _modalBusy = false;
        }
    }

    private async Task SubmitCreateClientAsync()
    {
        _modalErr = "";
        _modalBusy = true;
        try
        {
            var res = await Api.CreateOAuthClientAsync(_clientName, _clientRedirect);
            if (!res.Ok || res.Data is null)
            {
                _modalErr = res.Error ?? (State.Zh ? "创建应用失败" : "Failed to create client");
                return;
            }
            await RefreshOverviewAsync();
            await CloseModalAsync();
            _ = State.ShowNoticeAsync(State.Zh ? $"已创建应用「{res.Data.Name}」" : $"Created client \"{res.Data.Name}\"");
        }
        finally
        {
            _modalBusy = false;
        }
    }

    private async Task SubmitConfirmDeleteAsync()
    {
        _modalErr = "";
        _modalBusy = true;
        try
        {
            var res = _delKind switch
            {
                "user" when long.TryParse(_delId, out var uid) => await Api.DeleteUserAdminAsync(uid),
                "invite" => await Api.DeleteInviteAsync(_delId),
                "client" => await Api.DeleteOAuthClientAsync(_delId),
                _ => new ApiResponse<OkResponse>(false, 400, null, "Invalid kind"),
            };
            if (!res.Ok || res.Data?.Ok == false)
            {
                _modalErr = res.Error ?? (State.Zh ? "删除操作失败" : "Delete failed");
                return;
            }
            var label = _delLabel;
            await RefreshOverviewAsync();
            await CloseModalAsync();
            _ = State.ShowNoticeAsync(State.Zh ? $"已删除 {label}" : $"Deleted {label}");
        }
        finally
        {
            _modalBusy = false;
        }
    }

    public void Dispose() => State.OnChange -= HandleStateChanged;
}
