"""Transactional email sender powered by Resend HTTPS API (pure Python stdlib)."""

from __future__ import annotations

import html
import json
import urllib.error
import urllib.request
from typing import Any


RESEND_API_URL = "https://api.resend.com/emails"


def send_resend_email(
    api_key: str,
    mail_from: str,
    to_email: str,
    subject: str,
    html_body: str,
    text_body: str = "",
) -> dict[str, Any]:
    """Send a single email via Resend REST API and return parsed JSON response."""
    if not api_key:
        raise RuntimeError("RESEND_API_KEY 未配置，无法发送邮件")
    if not mail_from:
        raise RuntimeError("MAIL_FROM 未配置，无法发送邮件")

    payload: dict[str, Any] = {
        "from": mail_from,
        "to": [to_email],
        "subject": subject,
        "html": html_body,
    }
    if text_body:
        payload["text"] = text_body

    data = json.dumps(payload).encode("utf-8")
    req = urllib.request.Request(
        RESEND_API_URL,
        data=data,
        method="POST",
        headers={
            "Authorization": f"Bearer {api_key}",
            "Content-Type": "application/json",
            "User-Agent": "orbital-auth/1.0",
        },
    )
    try:
        with urllib.request.urlopen(req, timeout=15) as resp:
            raw = resp.read().decode("utf-8", errors="replace")
            return json.loads(raw) if raw else {}
    except urllib.error.HTTPError as exc:
        body = exc.read().decode("utf-8", errors="replace")
        detail = body
        try:
            parsed = json.loads(body)
            detail = parsed.get("message") or parsed.get("name") or body
        except Exception:
            pass
        raise RuntimeError(f"Resend API 错误 (HTTP {exc.code}): {detail}") from exc
    except urllib.error.URLError as exc:
        raise RuntimeError(f"Resend 网络请求失败: {exc.reason}") from exc


def build_code_email(
    site_title: str,
    purpose: str,
    code: str,
    expires_minutes: int = 10,
) -> tuple[str, str, str]:
    """Return (subject, html_body, text_body) for verification or password reset codes."""
    safe_site = html.escape(site_title)
    safe_code = html.escape(code)
    if purpose == "reset":
        action_label = "重置登录密码"
        subject = f"[{site_title}] 密码重置验证码：{code}"
        hint = "你正在申请重置账号密码。若非本人操作，请忽略此邮件并检查账号安全。"
    else:
        action_label = "完成账号注册"
        subject = f"[{site_title}] 邮箱验证码：{code}"
        hint = "你正在注册统一身份账号。若非本人操作，请忽略此邮件。"

    html_body = f"""<!doctype html>
<html lang="zh-CN">
<body style="margin:0;padding:24px;background:#0b1020;color:#e5e7eb;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,sans-serif;">
  <div style="max-width:520px;margin:0 auto;background:#111827;border:1px solid #1f2937;border-radius:14px;padding:28px;">
    <div style="font-size:13px;letter-spacing:0.08em;text-transform:uppercase;color:#38bdf8;font-weight:600;">{safe_site}</div>
    <h1 style="margin:10px 0 8px;font-size:20px;color:#f9fafb;">{action_label}</h1>
    <p style="margin:0 0 20px;font-size:14px;line-height:1.6;color:#9ca3af;">{hint}</p>
    <div style="background:#0b1220;border:1px dashed #38bdf8;border-radius:10px;padding:18px;text-align:center;margin-bottom:20px;">
      <div style="font-size:32px;font-weight:700;letter-spacing:0.28em;color:#f8fafc;font-family:ui-monospace,SFMono-Regular,Menlo,monospace;">{safe_code}</div>
    </div>
    <p style="margin:0;font-size:12px;color:#6b7280;">验证码有效期为 {expires_minutes} 分钟，请勿泄露给他人。</p>
  </div>
</body>
</html>"""

    text_body = (
        f"[{site_title}] {action_label}\n\n"
        f"您的验证码是：{code}\n"
        f"有效期 {expires_minutes} 分钟。{hint}"
    )
    return subject, html_body, text_body


def build_test_email(
    site_title: str,
    issuer: str,
    to_email: str,
    actor: str,
) -> tuple[str, str, str]:
    """Return (subject, html_body, text_body) for admin Resend connectivity test."""
    safe_site = html.escape(site_title)
    safe_issuer = html.escape(issuer)
    safe_to = html.escape(to_email)
    safe_actor = html.escape(actor)
    subject = f"[{site_title}] Resend 邮件服务测试成功"
    html_body = f"""<!doctype html>
<html lang="zh-CN">
<body style="margin:0;padding:24px;background:#0b1020;color:#e5e7eb;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,sans-serif;">
  <div style="max-width:520px;margin:0 auto;background:#111827;border:1px solid #1f2937;border-radius:14px;padding:28px;">
    <div style="font-size:13px;letter-spacing:0.08em;text-transform:uppercase;color:#34d399;font-weight:600;">{safe_site} · SMTP / API TEST</div>
    <h1 style="margin:10px 0 8px;font-size:20px;color:#f9fafb;">Resend 发信链路工作正常</h1>
    <p style="margin:0 0 16px;font-size:14px;line-height:1.6;color:#9ca3af;">这封测试邮件由管理员 <strong style="color:#f9fafb;">{safe_actor}</strong> 从统一身份中心发起。</p>
    <div style="background:#0b1220;border:1px solid #1f2937;border-radius:10px;padding:14px;font-size:13px;line-height:1.7;color:#cbd5e1;">
      <div>Issuer: <code>{safe_issuer}</code></div>
      <div>Recipient: <code>{safe_to}</code></div>
    </div>
  </div>
</body>
</html>"""
    text_body = (
        f"[{site_title}] Resend 发信链路工作正常\n"
        f"Actor: {actor}\n"
        f"Issuer: {issuer}\n"
        f"Recipient: {to_email}\n"
    )
    return subject, html_body, text_body
