using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Encodings.Web;

namespace OrbitalAuth.Web.Services;

/// <summary>Transactional email sender powered by the Resend HTTPS API.</summary>
public sealed class Mailer(IHttpClientFactory httpFactory, AuthSettings settings)
{
    public const string ResendApiUrl = "https://api.resend.com/emails";

    public async Task<string> SendAsync(string toEmail, string subject, string htmlBody, string textBody = "",
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(settings.ResendApiKey)) throw new MailException("RESEND_API_KEY 未配置，无法发送邮件");
        if (string.IsNullOrEmpty(settings.MailFrom)) throw new MailException("MAIL_FROM 未配置，无法发送邮件");

        var payload = new Dictionary<string, object>
        {
            ["from"] = settings.MailFrom,
            ["to"] = new[] { toEmail },
            ["subject"] = subject,
            ["html"] = htmlBody,
        };
        if (textBody.Length > 0) payload["text"] = textBody;

        var client = httpFactory.CreateClient("resend");
        using var req = new HttpRequestMessage(HttpMethod.Post, ResendApiUrl)
        {
            Content = JsonContent.Create(payload),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ResendApiKey);
        req.Headers.UserAgent.ParseAdd("orbital-auth/2.0");

        HttpResponseMessage resp;
        try
        {
            resp = await client.SendAsync(req, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new MailException($"Resend 网络请求失败: {ex.Message}");
        }

        using (resp)
        {
            var raw = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                var detail = raw;
                try
                {
                    using var doc = JsonDocument.Parse(raw);
                    if (doc.RootElement.TryGetProperty("message", out var m) && m.GetString() is { Length: > 0 } msg) detail = msg;
                    else if (doc.RootElement.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } name) detail = name;
                }
                catch (JsonException)
                {
                    // keep raw body
                }
                throw new MailException($"Resend API 错误 (HTTP {((int)resp.StatusCode).ToString(CultureInfo.InvariantCulture)}): {detail}");
            }

            try
            {
                using var doc = JsonDocument.Parse(string.IsNullOrEmpty(raw) ? "{}" : raw);
                return doc.RootElement.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "";
            }
            catch (JsonException)
            {
                return "";
            }
        }
    }

    private static string E(string s) => HtmlEncoder.Default.Encode(s);

    public static (string Subject, string Html, string Text) BuildCodeEmail(string siteTitle, string purpose, string code,
        int expiresMinutes = 10)
    {
        string actionLabel, subject, hint;
        if (string.Equals(purpose, "reset", StringComparison.Ordinal))
        {
            actionLabel = "重置登录密码";
            subject = $"[{siteTitle}] 密码重置验证码：{code}";
            hint = "你正在申请重置账号密码。若非本人操作，请忽略此邮件并检查账号安全。";
        }
        else
        {
            actionLabel = "完成账号注册";
            subject = $"[{siteTitle}] 邮箱验证码：{code}";
            hint = "你正在注册统一身份账号。若非本人操作，请忽略此邮件。";
        }

        var html = $"""
            <!doctype html>
            <html lang="zh-CN">
            <body style="margin:0;padding:24px;background:#0b1020;color:#e5e7eb;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,sans-serif;">
              <div style="max-width:520px;margin:0 auto;background:#111827;border:1px solid #1f2937;border-radius:14px;padding:28px;">
                <div style="font-size:13px;letter-spacing:0.08em;text-transform:uppercase;color:#38bdf8;font-weight:600;">{E(siteTitle)}</div>
                <h1 style="margin:10px 0 8px;font-size:20px;color:#f9fafb;">{actionLabel}</h1>
                <p style="margin:0 0 20px;font-size:14px;line-height:1.6;color:#9ca3af;">{hint}</p>
                <div style="background:#0b1220;border:1px dashed #38bdf8;border-radius:10px;padding:18px;text-align:center;margin-bottom:20px;">
                  <div style="font-size:32px;font-weight:700;letter-spacing:0.28em;color:#f8fafc;font-family:ui-monospace,SFMono-Regular,Menlo,monospace;">{E(code)}</div>
                </div>
                <p style="margin:0;font-size:12px;color:#6b7280;">验证码有效期为 {expiresMinutes.ToString(CultureInfo.InvariantCulture)} 分钟，请勿泄露给他人。</p>
              </div>
            </body>
            </html>
            """;
        var text = $"[{siteTitle}] {actionLabel}\n\n您的验证码是：{code}\n有效期 {expiresMinutes.ToString(CultureInfo.InvariantCulture)} 分钟。{hint}";
        return (subject, html, text);
    }

    public static (string Subject, string Html, string Text) BuildTestEmail(string siteTitle, string issuer, string toEmail,
        string actor)
    {
        var subject = $"[{siteTitle}] Resend 邮件服务测试成功";
        var html = $"""
            <!doctype html>
            <html lang="zh-CN">
            <body style="margin:0;padding:24px;background:#0b1020;color:#e5e7eb;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,sans-serif;">
              <div style="max-width:520px;margin:0 auto;background:#111827;border:1px solid #1f2937;border-radius:14px;padding:28px;">
                <div style="font-size:13px;letter-spacing:0.08em;text-transform:uppercase;color:#34d399;font-weight:600;">{E(siteTitle)} · SMTP / API TEST</div>
                <h1 style="margin:10px 0 8px;font-size:20px;color:#f9fafb;">Resend 发信链路工作正常</h1>
                <p style="margin:0 0 16px;font-size:14px;line-height:1.6;color:#9ca3af;">这封测试邮件由管理员 <strong style="color:#f9fafb;">{E(actor)}</strong> 从统一身份中心发起。</p>
                <div style="background:#0b1220;border:1px solid #1f2937;border-radius:10px;padding:14px;font-size:13px;line-height:1.7;color:#cbd5e1;">
                  <div>Issuer: <code>{E(issuer)}</code></div>
                  <div>Recipient: <code>{E(toEmail)}</code></div>
                </div>
              </div>
            </body>
            </html>
            """;
        var text = $"[{siteTitle}] Resend 发信链路工作正常\nActor: {actor}\nIssuer: {issuer}\nRecipient: {toEmail}\n";
        return (subject, html, text);
    }
}
