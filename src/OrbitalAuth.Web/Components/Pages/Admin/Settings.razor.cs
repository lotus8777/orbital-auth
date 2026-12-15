using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using OrbitalAuth.Web.Client;

namespace OrbitalAuth.Web.Components.Pages.Admin;

public partial class Settings : IAsyncDisposable
{
    [Inject] private OrbitalApiClient Api { get; set; } = default!;
    [Inject] private OrbitalAppState State { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    private bool _disposed;
    private string? _modal;
    private string _modalErr = "";
    private bool _modalBusy;

    private string _setSiteTitle = "";
    private string _setSiteSubtitle = "";
    private string _setRegMode = "invite";
    private bool _setReqEmailVerify = true;

    private string _testEmailTo = "";

    protected override void OnInitialized() => State.OnChange += HandleStateChanged;

    private void HandleStateChanged()
    {
        if (!_disposed) _ = InvokeAsync(StateHasChanged);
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
        if (State.AdminOverview is not { } overview) return Task.CompletedTask;
        _setSiteTitle = overview.Config.SiteTitle;
        _setSiteSubtitle = overview.Config.SiteSubtitle;
        _setRegMode = overview.Config.RegistrationMode;
        _setReqEmailVerify = overview.Config.RequireEmailVerify;
        return OpenModalAsync("editSettings");
    }

    private Task OpenTestEmailModalAsync()
    {
        _testEmailTo = State.User?.Email ?? "hi@1x2y.uk";
        return OpenModalAsync("testEmail");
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
            await State.RefreshAdminOverviewAsync();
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

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        State.OnChange -= HandleStateChanged;
        if (_modal is not null)
        {
            _modal = null;
            try
            {
                await JS.InvokeVoidAsync("orbitalAuth.setModalOpen", false);
            }
            catch (Exception ex) when (ex is JSDisconnectedException or TaskCanceledException or InvalidOperationException)
            {
            }
        }
    }
}
