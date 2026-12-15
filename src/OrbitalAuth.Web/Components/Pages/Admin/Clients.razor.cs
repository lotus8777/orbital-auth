using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using OrbitalAuth.Web.Client;
using OrbitalAuth.Web.Services;

namespace OrbitalAuth.Web.Components.Pages.Admin;

public partial class Clients : IAsyncDisposable
{
    [Inject] private OrbitalApiClient Api { get; set; } = default!;
    [Inject] private OrbitalAppState State { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    private bool _disposed;
    private CancellationTokenSource? _copyCts;
    private string _copiedClientId = "";
    private string? _modal;
    private string _modalErr = "";
    private bool _modalBusy;

    private string _clientName = "";
    private string _clientRedirect = "";

    private OAuthClientDto? _deleteTarget;

    protected override void OnInitialized() => State.OnChange += HandleStateChanged;

    private void HandleStateChanged()
    {
        if (!_disposed) _ = InvokeAsync(StateHasChanged);
    }

    private async Task CopySecretAsync(string clientId, string secret)
    {
        _copyCts?.Cancel();
        _copyCts?.Dispose();
        var cts = new CancellationTokenSource();
        _copyCts = cts;

        await JS.InvokeVoidAsync("orbitalAuth.copyText", secret);
        _copiedClientId = clientId;
        StateHasChanged();
        try
        {
            await Task.Delay(1800, cts.Token);
            if (!_disposed && string.Equals(_copiedClientId, clientId, StringComparison.Ordinal))
            {
                _copiedClientId = "";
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

    private Task OpenCreateClientModalAsync()
    {
        _clientName = "";
        _clientRedirect = "";
        return OpenModalAsync("createClient");
    }

    private Task OpenDeleteClientModalAsync(OAuthClientDto target)
    {
        _deleteTarget = target;
        return OpenModalAsync("confirmDelete");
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
            await State.RefreshAdminOverviewAsync();
            await CloseModalAsync();
            _ = State.ShowNoticeAsync(State.Zh ? $"已创建应用「{res.Data.Name}」" : $"Created client \"{res.Data.Name}\"");
        }
        finally
        {
            _modalBusy = false;
        }
    }

    private async Task SubmitDeleteClientAsync()
    {
        if (_deleteTarget is null) return;
        _modalErr = "";
        _modalBusy = true;
        try
        {
            var target = _deleteTarget;
            var res = await Api.DeleteOAuthClientAsync(target.ClientId);
            if (!res.Ok || res.Data?.Ok == false)
            {
                _modalErr = res.Error ?? (State.Zh ? "删除操作失败" : "Delete failed");
                return;
            }
            await State.RefreshAdminOverviewAsync();
            await CloseModalAsync();
            _ = State.ShowNoticeAsync(State.Zh ? $"已删除 {target.Name}" : $"Deleted {target.Name}");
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
