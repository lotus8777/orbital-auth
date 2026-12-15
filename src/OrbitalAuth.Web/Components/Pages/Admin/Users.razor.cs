using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using OrbitalAuth.Web.Client;
using OrbitalAuth.Web.Services;

namespace OrbitalAuth.Web.Components.Pages.Admin;

public partial class Users : IAsyncDisposable
{
    [Inject] private OrbitalApiClient Api { get; set; } = default!;
    [Inject] private OrbitalAppState State { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    private bool _disposed;
    private string? _modal;
    private string _modalErr = "";
    private bool _modalBusy;

    private UserDto? _editUserTarget;
    private string _editUserRole = "user";
    private string _editUserStatus = "active";

    private UserDto? _deleteTarget;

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

    private Task OpenEditUserModalAsync(UserDto target)
    {
        _editUserTarget = target;
        _editUserRole = target.Role;
        _editUserStatus = target.Status;
        return OpenModalAsync("editUser");
    }

    private Task OpenDeleteUserModalAsync(UserDto target)
    {
        _deleteTarget = target;
        return OpenModalAsync("confirmDelete");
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
            await State.RefreshAdminOverviewAsync();
            await CloseModalAsync();
            _ = State.ShowNoticeAsync(State.Zh ? $"已更新用户 @{uname}" : $"Updated @{uname}");
        }
        finally
        {
            _modalBusy = false;
        }
    }

    private async Task SubmitDeleteUserAsync()
    {
        if (_deleteTarget is null) return;
        _modalErr = "";
        _modalBusy = true;
        try
        {
            var res = await Api.DeleteUserAdminAsync(_deleteTarget.Id);
            if (!res.Ok || res.Data?.Ok == false)
            {
                _modalErr = res.Error ?? (State.Zh ? "删除操作失败" : "Delete failed");
                return;
            }
            var label = $"@{_deleteTarget.Username}";
            await State.RefreshAdminOverviewAsync();
            await CloseModalAsync();
            _ = State.ShowNoticeAsync(State.Zh ? $"已删除 {label}" : $"Deleted {label}");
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
