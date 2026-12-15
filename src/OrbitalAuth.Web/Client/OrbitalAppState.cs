using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using OrbitalAuth.Web.Services;

namespace OrbitalAuth.Web.Client;

/// <summary>
/// Scoped UI state shared across Blazor pages (theme, language, current user, site config, notices).
/// </summary>
public sealed class OrbitalAppState(OrbitalApiClient api, IJSRuntime js, NavigationManager nav)
{
    public bool Dark { get; private set; } = true;
    public string Lang { get; private set; } = "zh";
    public bool Zh => string.Equals(Lang, "zh", StringComparison.Ordinal);

    public AuthConfig Config { get; private set; } = new("1x2y ID", "Unified Identity & SSO Hub", "invite", true, false);
    public UserDto? User { get; private set; }
    public AdminOverview? AdminOverview { get; private set; }
    public string? AdminOverviewError { get; private set; }
    public bool Initialized { get; private set; }
    public string Origin { get; private set; } = "";
    public string Notice { get; private set; } = "";
    public string Error { get; private set; } = "";

    public event Action? OnChange;

    public void NotifyChanged() => OnChange?.Invoke();

    public void SetError(string msg)
    {
        Error = msg;
        NotifyChanged();
    }

    public void ClearMessages()
    {
        Notice = "";
        Error = "";
        NotifyChanged();
    }

    public async Task ShowNoticeAsync(string msg)
    {
        Notice = msg;
        NotifyChanged();
        await Task.Delay(4500);
        if (string.Equals(Notice, msg, StringComparison.Ordinal))
        {
            Notice = "";
            NotifyChanged();
        }
    }

    public async Task EnsureInitializedAsync()
    {
        if (Initialized) return;
        Dark = await js.InvokeAsync<bool>("orbitalAuth.getTheme");
        Lang = await js.InvokeAsync<string>("orbitalAuth.getLang");
        Origin = await js.InvokeAsync<string>("orbitalAuth.getOrigin");
        await js.InvokeVoidAsync("orbitalAuth.setTheme", Dark);
        await RefreshSessionAsync();
        Initialized = true;
        NotifyChanged();
    }

    public async Task RefreshSessionAsync()
    {
        var cfgTask = api.GetConfigAsync();
        var meTask = api.GetMeAsync();
        await Task.WhenAll(cfgTask, meTask);

        if (cfgTask.Result.Ok && cfgTask.Result.Data is { } cfg)
        {
            Config = cfg;
            await js.InvokeVoidAsync("orbitalAuth.setTitle", $"{cfg.SiteTitle} · {cfg.SiteSubtitle}");
        }
        if (meTask.Result.Ok && meTask.Result.Data is { } me)
        {
            User = me.User;
        }
        else if (meTask.Result.Status == 401)
        {
            User = null;
            AdminOverview = null;
        }
        NotifyChanged();
    }

    public void ApplyConfig(AuthConfig cfg)
    {
        Config = cfg;
        if (AdminOverview is not null)
        {
            AdminOverview = AdminOverview with { Config = cfg };
        }
        NotifyChanged();
    }

    public async Task RefreshAdminOverviewAsync()
    {
        AdminOverviewError = null;
        var res = await api.GetAdminOverviewAsync();
        if (res.Ok && res.Data is not null)
        {
            AdminOverview = res.Data;
            NotifyChanged();
            return;
        }
        if (res.Status == 401)
        {
            User = null;
            AdminOverview = null;
            NotifyChanged();
            nav.NavigateTo("/login");
            return;
        }
        AdminOverviewError = res.Error ?? (Zh ? "加载管理数据失败" : "Failed to load admin data");
        NotifyChanged();
    }

    public void ApplyUser(UserDto? user)
    {
        User = user;
        NotifyChanged();
    }

    public async Task ToggleThemeAsync()
    {
        Dark = !Dark;
        await js.InvokeVoidAsync("orbitalAuth.setTheme", Dark);
        NotifyChanged();
    }

    public async Task ToggleLangAsync()
    {
        Lang = Zh ? "en" : "zh";
        await js.InvokeVoidAsync("orbitalAuth.setLang", Lang);
        NotifyChanged();
    }

    public async Task LogoutAsync()
    {
        await api.LogoutAsync();
        User = null;
        AdminOverview = null;
        AdminOverviewError = null;
        NotifyChanged();
        nav.NavigateTo("/login", forceLoad: true);
    }

    public static bool IsAllowedReturnToHost(string? raw, out string targetUrl)
    {
        targetUrl = "";
        var ret = ApiEndpoints.NormalizeReturnTo(raw);
        if (string.IsNullOrEmpty(ret)) return false;
        if (!Uri.TryCreate(ret, UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, "https", StringComparison.Ordinal)) return false;
        if (uri.Host.Equals("1x2y.uk", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".1x2y.uk", StringComparison.OrdinalIgnoreCase))
        {
            targetUrl = uri.ToString();
            return true;
        }
        return false;
    }

    public static string FormatTs(double ts, string emptyLabel = "-")
    {
        if (ts <= 0) return emptyLabel;
        return DateTimeOffset.FromUnixTimeMilliseconds((long)(ts * 1000)).LocalDateTime.ToString("yyyy/M/d HH:mm:ss");
    }
}
