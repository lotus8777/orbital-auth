using System.Globalization;
using Microsoft.AspNetCore.Authentication;
using OrbitalAuth.Web.Client;
using OrbitalAuth.Web.Components;
using OrbitalAuth.Web.Services;

var baseDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
// When running from `dotnet run` or published output, also check ContentRootPath for `.env`
var builder = WebApplication.CreateBuilder(args);
var envBaseDir = File.Exists(Path.Combine(builder.Environment.ContentRootPath, ".env"))
    ? builder.Environment.ContentRootPath
    : File.Exists(Path.Combine(baseDir, ".env"))
        ? baseDir
        : builder.Environment.ContentRootPath;

var settings = AuthSettings.Load(envBaseDir);

// Configure Kestrel listen URL from HOST / PORT if ASPNETCORE_URLS is not explicitly set.
if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
{
    builder.WebHost.UseUrls($"http://{settings.Host}:{settings.Port.ToString(CultureInfo.InvariantCulture)}");
}

builder.Services.AddSingleton(settings);
builder.Services.AddSingleton<AuthDb>();
builder.Services.AddSingleton<CaptchaService>();
builder.Services.AddSingleton<Mailer>();
builder.Services.AddHttpClient("resend", client => client.Timeout = TimeSpan.FromSeconds(15));

builder.Services.AddAuthentication(SessionAuthHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, SessionAuthHandler>(SessionAuthHandler.SchemeName, _ => { });
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHttpContextAccessor();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddScoped<OrbitalApiClient>();
builder.Services.AddScoped<OrbitalAppState>();

var app = builder.Build();

// Ensure SQLite schema + seed admin/OAuth client are initialized at startup.
_ = app.Services.GetRequiredService<AuthDb>();
Console.WriteLine($"[orbital-auth] listening on http://{settings.Host}:{settings.Port.ToString(CultureInfo.InvariantCulture)} (issuer={settings.Issuer})");
if (settings.GeneratedPasswordNotice)
{
    Console.WriteLine($"[orbital-auth] generated initial admin password: {settings.AdminPassword}");
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.MapStaticAssets();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapOrbitalAuthApi();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
