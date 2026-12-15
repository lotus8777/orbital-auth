using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using OrbitalAuth.Web.Client;

namespace OrbitalAuth.Web.Components.Pages.Admin;

public partial class Invites : IAsyncDisposable
{
    [Inject] private OrbitalApiClient Api { get; set; } = default!;
    [Inject] private OrbitalAppState State { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    private bool _disposed;
    private CancellationTokenSource? _copyCts;
    private string _copiedCode = "";
    private string? _modal;
    private string _modalErr = "";
    private bool _modalBusy;

    private string _inviteNote = "";
    private int _inviteUses = 1;
    private int _inviteHours = 168;

    private string _deleteCode = "";

    protected override void OnInitialized() => State.OnChange += HandleStateChanged;

    private void HandleStateChanged()
    {
        if (!_disposed) _ = InvokeAsync(StateHasChanged);
    }

    private async Task CopyInviteLinkAsync(string code, string link)
    {
        _copyCts?.Cancel();
        _copyCts?.Dispose();
        var cts = new CancellationTokenSource();
        _copyCts = cts;

        await JS.InvokeVoidAsync("orbitalAuth.copyText", link);
        _copiedCode = code;
        StateHasChanged();
        try
        {
            await Task.Delay(1800, cts.Token);
            if (!_disposed && string.Equals(_copiedCode, code, StringComparison.Ordinal))
            {
                _copiedCode = "";
                StateHasChanged();
            }
        }
        catch (TaskCanceledException)
        {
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

    private Task OpenCreateInviteModalAsync()
    {
        _inviteNote = "";
        _inviteUses = 1;
        _inviteHours = 168;
        return OpenModalAsync("createInvite");
    }

    private Task OpenDeleteInviteModalAsync(string code)
    {
        _deleteCode = code;
        return OpenModalAsync("confirmDelete");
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
            await State.RefreshAdminOverviewAsync();
            await CloseModalAsync();
            _ = State.ShowNoticeAsync(State.Zh ? $"已生成邀请码 {res.Data.Code}" : $"Invite created: {res.Data.Code}");
        }
        finally
        {
            _modalBusy = false;
        }
    }

    private async Task SubmitDeleteInviteAsync()
    {
        if (string.IsNullOrEmpty(_deleteCode)) return;
        _modalErr = "";
        _modalBusy = true;
        try
        {
            var code = _deleteCode;
            var res = await Api.DeleteInviteAsync(code);
            if (!res.Ok || res.Data?.Ok == false)
            {
                _modalErr = res.Error ?? (State.Zh ? "删除操作失败" : "Delete failed");
                return;
            }
            await State.RefreshAdminOverviewAsync();
            await CloseModalAsync();
            _ = State.ShowNoticeAsync(State.Zh ? $"已删除 {code}" : $"Deleted {code}");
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
        _copyCts?.Cancel();
        _copyCts?.Dispose();
        _copyCts = null;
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
