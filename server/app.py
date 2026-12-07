"""Pure Python 3 stdlib HTTP server for Orbital Auth SSO."""

from __future__ import annotations

import hashlib
import hmac
import json
import mimetypes
import secrets
import signal
import threading
import time
from http import HTTPStatus
from http.cookies import SimpleCookie
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Any
from urllib.parse import parse_qs, urlparse

from server.config import Settings, load_settings
from server.db import AuthDB, SESSION_COOKIE_MAX_AGE, SESSION_TTL_SEC
from server.mailer import build_code_email, build_test_email, send_resend_email

CAPTCHA_ALPHABET = "ABCDEFGHJKMNPQRSTUVWXYZ23456789"
CAPTCHA_TTL_SEC = 300


def _normalize_return_to(ret: str) -> str:
    ret = (ret or "").strip()
    if ret == "https://3x4y.us.ci" or ret.startswith("https://3x4y.us.ci/"):
        return "https://sub.1x2y.uk" + (ret[len("https://3x4y.us.ci"):] or "/")
    return ret


def make_captcha(secret: str) -> tuple[str, str]:
    """Generate a 4-char captcha code and signed stateless cookie token."""
    code = "".join(secrets.choice(CAPTCHA_ALPHABET) for _ in range(4))
    exp = str(int(time.time()) + CAPTCHA_TTL_SEC)
    sig = hmac.new(
        secret.encode("utf-8"),
        f"{code.lower()}|{exp}".encode("utf-8"),
        hashlib.sha256,
    ).hexdigest()
    return code, f"{exp}.{sig}"


def verify_captcha(
    secret: str,
    used_store: dict[str, int],
    lock: threading.Lock,
    cookie_val: str,
    answer: str,
) -> bool:
    """Verify captcha answer (case-insensitive) once before expiring/replay."""
    try:
        exp_s, sig = str(cookie_val or "").split(".", 1)
        exp = int(exp_s)
        if exp < time.time():
            return False
        expected = hmac.new(
            secret.encode("utf-8"),
            f"{str(answer or '').strip().lower()}|{exp_s}".encode("utf-8"),
            hashlib.sha256,
        ).hexdigest()
        if not hmac.compare_digest(expected, sig):
            return False
        with lock:
            if sig in used_store:
                return False
            now = int(time.time())
            for k in [k for k, v in used_store.items() if v < now]:
                del used_store[k]
            used_store[sig] = exp
            while len(used_store) > 8192:
                used_store.pop(next(iter(used_store)), None)
        return True
    except Exception:
        return False


def render_captcha_svg(code: str) -> bytes:
    """Render a 120x44 SVG captcha with interference lines, dots, and rotated glyphs."""
    colors = ("#D81B60", "#2563eb", "#dc2626", "#059669", "#7c3aed", "#334155")
    parts = [
        '<svg xmlns="http://www.w3.org/2000/svg" width="120" height="44" viewBox="0 0 120 44">',
        '<rect width="120" height="44" fill="#f4f6fa"/>',
    ]
    for _ in range(4):
        x1, y1 = secrets.randbelow(120), secrets.randbelow(44)
        x2, y2 = secrets.randbelow(120), secrets.randbelow(44)
        parts.append(
            f'<line x1="{x1}" y1="{y1}" x2="{x2}" y2="{y2}" stroke="{secrets.choice(colors)}" stroke-width="1" opacity="0.45"/>'
        )
    for i, ch in enumerate(code):
        x = 14 + i * 26
        y = 30 + secrets.randbelow(7) - 3
        rot = secrets.randbelow(41) - 20
        parts.append(
            f'<text x="{x}" y="{y}" font-family="monospace" font-size="24" font-weight="bold" '
            f'fill="{secrets.choice(colors)}" transform="rotate({rot} {x} {y})">{ch}</text>'
        )
    for _ in range(24):
        parts.append(
            f'<circle cx="{secrets.randbelow(120)}" cy="{secrets.randbelow(44)}" r="1" fill="{secrets.choice(colors)}" opacity="0.5"/>'
        )
    parts.append("</svg>")
    return "".join(parts).encode("utf-8")


def make_handler(settings: Settings, db: AuthDB) -> type[BaseHTTPRequestHandler]:
    mimetypes.init()
    mimetypes.add_type("application/javascript", ".js")
    mimetypes.add_type("text/css", ".css")
    mimetypes.add_type("image/svg+xml", ".svg")
    mimetypes.add_type("font/woff2", ".woff2")
    mimetypes.add_type("font/woff", ".woff")
    mimetypes.add_type("video/mp4", ".mp4")
    mimetypes.add_type("image/webp", ".webp")
    mimetypes.add_type("image/png", ".png")
    mimetypes.add_type("image/jpeg", ".jpg")

    captcha_lock = threading.Lock()
    used_captchas: dict[str, int] = {}

    class AuthHandler(BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"

        def log_message(self, format: str, *args: Any) -> None:
            pass

        def _client_ip(self) -> str:
            xff = self.headers.get("X-Forwarded-For", "").strip()
            if xff:
                return xff.split(",")[0].strip()
            return self.headers.get("X-Real-IP", "") or (self.client_address[0] if self.client_address else "")

        def _read_cookie(self, name: str) -> str:
            raw = self.headers.get("Cookie", "")
            if not raw:
                return ""
            c = SimpleCookie()
            try:
                c.load(raw)
            except Exception:
                return ""
            morsel = c.get(name)
            return morsel.value if morsel else ""

        def _read_cookie_token(self) -> str | None:
            return self._read_cookie(settings.cookie_name) or None

        def _bearer_token(self) -> str | None:
            auth = self.headers.get("Authorization", "")
            if auth.lower().startswith("bearer "):
                return auth[7:].strip()
            return None

        def _current_user(self) -> dict[str, Any] | None:
            tok = self._read_cookie_token() or self._bearer_token()
            return db.verify_session(tok)

        def _cookie_header(self, value: str, max_age: int) -> str:
            parts = [
                f"{settings.cookie_name}={value}",
                "Path=/",
                "HttpOnly",
                "SameSite=Lax",
                f"Max-Age={max_age}",
            ]
            if settings.cookie_domain:
                parts.append(f"Domain={settings.cookie_domain}")
                parts.append("Secure")
            return "; ".join(parts)

        def _captcha_cookie_header(self, value: str, max_age: int) -> str:
            parts = [
                f"orbital_cap={value}",
                "Path=/",
                "HttpOnly",
                "SameSite=Lax",
                f"Max-Age={max_age}",
            ]
            if settings.issuer.startswith("https://"):
                parts.append("Secure")
            return "; ".join(parts)

        def _send_bytes(
            self,
            status: int,
            body: bytes,
            content_type: str,
            extra_headers: list[tuple[str, str]] | None = None,
        ) -> None:
            self.send_response(status)
            self.send_header("Content-Type", content_type)
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Cache-Control", "no-store")
            if extra_headers:
                for k, v in extra_headers:
                    self.send_header(k, v)
            self.end_headers()
            if self.command != "HEAD":
                self.wfile.write(body)

        def _send_json(
            self,
            status: int,
            data: Any,
            extra_headers: list[tuple[str, str]] | None = None,
        ) -> None:
            raw = json.dumps(data, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
            self._send_bytes(status, raw, "application/json; charset=utf-8", extra_headers)

        def _read_body(self, max_bytes: int = 131072) -> bytes:
            try:
                length = int(self.headers.get("Content-Length", "0"))
            except ValueError:
                raise ValueError("Invalid Content-Length")
            if length <= 0 or length > max_bytes:
                raise ValueError("Invalid request body length")
            return self.rfile.read(length)

        def _read_json(self) -> dict[str, Any]:
            raw = self._read_body()
            obj = json.loads(raw.decode("utf-8"))
            if not isinstance(obj, dict):
                raise ValueError("JSON body must be an object")
            return obj

        def _require_user(self) -> dict[str, Any] | None:
            user = self._current_user()
            if not user:
                self._send_json(HTTPStatus.UNAUTHORIZED, {"error": "Not authenticated"})
                return None
            return user

        def _require_admin(self) -> dict[str, Any] | None:
            user = self._require_user()
            if not user:
                return None
            if user["role"] != "admin":
                self._send_json(HTTPStatus.FORBIDDEN, {"error": "Admin role required"})
                return None
            return user

        def do_OPTIONS(self) -> None:
            self._send_bytes(
                HTTPStatus.NO_CONTENT,
                b"",
                "text/plain",
                [
                    ("Access-Control-Allow-Origin", "*"),
                    ("Access-Control-Allow-Methods", "GET, POST, PUT, DELETE, OPTIONS"),
                    ("Access-Control-Allow-Headers", "Authorization, Content-Type"),
                ],
            )

        def do_HEAD(self) -> None:
            self.do_GET()

        def do_GET(self) -> None:
            parsed = urlparse(self.path)
            path = parsed.path
            qs = parse_qs(parsed.query)

            if path == "/api/config":
                self._send_json(
                    HTTPStatus.OK,
                    db.get_config(email_enabled=bool(settings.resend_api_key)),
                )
                return

            if path == "/api/captcha":
                code, cap_val = make_captcha(settings.jwt_secret)
                svg_bytes = render_captcha_svg(code)
                self._send_bytes(
                    HTTPStatus.OK,
                    svg_bytes,
                    "image/svg+xml; charset=utf-8",
                    [("Set-Cookie", self._captcha_cookie_header(cap_val, CAPTCHA_TTL_SEC))],
                )
                return

            if path == "/api/me":
                user = self._current_user()
                extra = (
                    [("Set-Cookie", self._cookie_header("", 0))]
                    if not user and self._read_cookie_token()
                    else None
                )
                self._send_json(HTTPStatus.OK, {"authenticated": bool(user), "user": user}, extra)
                return

            if path == "/api/internal/verify":
                touch = (qs.get("touch") or ["1"])[0] != "0"
                tok = self._read_cookie_token() or self._bearer_token()
                user = db.verify_session(tok, touch=touch)
                if not user:
                    extra = (
                        [("Set-Cookie", self._cookie_header("", 0))]
                        if self._read_cookie_token()
                        else None
                    )
                    self._send_json(HTTPStatus.UNAUTHORIZED, {"authenticated": False, "user": None}, extra)
                    return
                self._send_json(HTTPStatus.OK, {"authenticated": True, "user": user})
                return

            if path == "/.well-known/openid-configuration":
                iss = settings.issuer
                self._send_json(
                    HTTPStatus.OK,
                    {
                        "issuer": iss,
                        "authorization_endpoint": f"{iss}/#/authorize",
                        "token_endpoint": f"{iss}/oauth/token",
                        "userinfo_endpoint": f"{iss}/oauth/userinfo",
                        "response_types_supported": ["code"],
                        "subject_types_supported": ["public"],
                        "id_token_signing_alg_values_supported": ["HS256"],
                        "scopes_supported": ["openid", "profile", "email"],
                    },
                )
                return

            if path == "/api/oauth/client":
                cid = (qs.get("client_id") or [""])[0].strip()
                client = db.get_oauth_client(cid)
                if not client:
                    self._send_json(HTTPStatus.NOT_FOUND, {"error": "Unknown OAuth client"})
                    return
                self._send_json(HTTPStatus.OK, client)
                return

            if path == "/oauth/userinfo":
                user = db.verify_oauth_token(self._bearer_token()) or self._current_user()
                if not user:
                    self._send_json(HTTPStatus.UNAUTHORIZED, {"error": "Invalid token"})
                    return
                self._send_json(
                    HTTPStatus.OK,
                    {
                        "sub": str(user["id"]),
                        "preferred_username": user["username"],
                        "name": user["display_name"],
                        "email": user["email"],
                        "role": user["role"],
                    },
                )
                return

            if path == "/api/admin/overview":
                if not self._require_admin():
                    return
                self._send_json(
                    HTTPStatus.OK,
                    db.get_admin_overview(email_enabled=bool(settings.resend_api_key)),
                )
                return

            self._serve_static(path)

        def do_POST(self) -> None:
            parsed = urlparse(self.path)
            path = parsed.path
            ip = self._client_ip()

            if path == "/api/email/send-code":
                if not settings.resend_api_key:
                    self._send_json(HTTPStatus.BAD_REQUEST, {"error": "服务端未配置邮件发送服务"})
                    return
                try:
                    body = self._read_json()
                    email = str(body.get("email") or "").strip().lower()
                    purpose = str(body.get("purpose") or "register").strip()
                    code = db.issue_email_code(email=email, purpose=purpose)
                    cfg = db.get_config(email_enabled=True)
                    subject, html_body, text_body = build_code_email(
                        site_title=cfg["site_title"],
                        purpose=purpose,
                        code=code,
                    )
                    send_resend_email(
                        api_key=settings.resend_api_key,
                        mail_from=settings.mail_from,
                        to_email=email,
                        subject=subject,
                        html_body=html_body,
                        text_body=text_body,
                    )
                except PermissionError as exc:
                    self._send_json(HTTPStatus.FORBIDDEN, {"error": str(exc)})
                    return
                except ValueError as exc:
                    self._send_json(HTTPStatus.BAD_REQUEST, {"error": str(exc)})
                    return
                except RuntimeError as exc:
                    self._send_json(HTTPStatus.BAD_GATEWAY, {"error": str(exc)})
                    return
                self._send_json(HTTPStatus.OK, {"ok": True, "expires_in": 600})
                return

            if path == "/api/register":
                try:
                    body = self._read_json()
                    user = db.register_user(
                        username=str(body.get("username") or ""),
                        email=str(body.get("email") or ""),
                        password=str(body.get("password") or ""),
                        display_name=str(body.get("display_name") or ""),
                        invite_code=str(body.get("invite_code") or ""),
                        ip=ip,
                        email_code=str(body.get("email_code") or ""),
                        enforce_email_verify=bool(settings.resend_api_key),
                    )
                    auth_res = db.authenticate(
                        user["username"],
                        str(body.get("password") or ""),
                        user_agent=self.headers.get("User-Agent", ""),
                        ip=ip,
                    )
                except PermissionError as exc:
                    self._send_json(HTTPStatus.FORBIDDEN, {"error": str(exc)})
                    return
                except ValueError as exc:
                    self._send_json(HTTPStatus.BAD_REQUEST, {"error": str(exc)})
                    return

                headers: list[tuple[str, str]] = []
                if auth_res:
                    raw_tok, user_dto = auth_res
                    headers.append(("Set-Cookie", self._cookie_header(raw_tok, int(SESSION_COOKIE_MAX_AGE))))
                    ret = _normalize_return_to(str(body.get("return_to") or ""))
                    redirect_url = ret if db.is_allowed_redirect(ret) else ""
                    self._send_json(HTTPStatus.OK, {"user": user_dto, "redirect_url": redirect_url}, headers)
                    return
                self._send_json(HTTPStatus.OK, {"user": user})
                return

            if path == "/api/login":
                try:
                    body = self._read_json()
                except ValueError as exc:
                    self._send_json(HTTPStatus.BAD_REQUEST, {"error": str(exc)})
                    return
                if not verify_captcha(
                    settings.jwt_secret,
                    used_captchas,
                    captcha_lock,
                    self._read_cookie("orbital_cap"),
                    str(body.get("captcha") or ""),
                ):
                    self._send_json(HTTPStatus.BAD_REQUEST, {"error": "验证码不正确或已过期"})
                    return
                try:
                    res = db.authenticate(
                        login=str(body.get("login") or ""),
                        password=str(body.get("password") or ""),
                        user_agent=self.headers.get("User-Agent", ""),
                        ip=ip,
                    )
                except PermissionError as exc:
                    self._send_json(HTTPStatus.FORBIDDEN, {"error": str(exc)})
                    return
                except ValueError as exc:
                    self._send_json(HTTPStatus.BAD_REQUEST, {"error": str(exc)})
                    return
                if not res:
                    self._send_json(HTTPStatus.UNAUTHORIZED, {"error": "Invalid username/email or password"})
                    return
                raw_tok, user = res
                ret = _normalize_return_to(str(body.get("return_to") or ""))
                redirect_url = ret if db.is_allowed_redirect(ret) else ""
                self._send_json(
                    HTTPStatus.OK,
                    {"user": user, "redirect_url": redirect_url},
                    [
                        ("Set-Cookie", self._cookie_header(raw_tok, int(SESSION_COOKIE_MAX_AGE))),
                        ("Set-Cookie", self._captcha_cookie_header("", 0)),
                    ],
                )
                return

            if path == "/api/logout":
                db.revoke_session(self._read_cookie_token(), ip=ip)
                self._send_json(
                    HTTPStatus.OK,
                    {"ok": True},
                    [("Set-Cookie", self._cookie_header("", 0))],
                )
                return

            if path == "/api/oauth/approve":
                user = self._require_user()
                if not user:
                    return
                try:
                    body = self._read_json()
                    code = db.create_oauth_code(
                        client_id=str(body.get("client_id") or ""),
                        user_id=user["id"],
                        redirect_uri=str(body.get("redirect_uri") or ""),
                        scope=str(body.get("scope") or "openid profile email"),
                    )
                except ValueError as exc:
                    self._send_json(HTTPStatus.BAD_REQUEST, {"error": str(exc)})
                    return
                self._send_json(HTTPStatus.OK, {"code": code})
                return

            if path == "/oauth/token":
                try:
                    ctype = self.headers.get("Content-Type", "")
                    if "application/json" in ctype:
                        body = self._read_json()
                    else:
                        raw = self._read_body().decode("utf-8")
                        qs = parse_qs(raw)
                        body = {k: v[0] for k, v in qs.items() if v}
                    tok_res = db.exchange_oauth_code(
                        code=str(body.get("code") or ""),
                        client_id=str(body.get("client_id") or ""),
                        client_secret=str(body.get("client_secret") or ""),
                        redirect_uri=str(body.get("redirect_uri") or ""),
                        issuer=settings.issuer,
                        jwt_secret=settings.jwt_secret,
                    )
                except PermissionError as exc:
                    self._send_json(HTTPStatus.UNAUTHORIZED, {"error": str(exc)})
                    return
                except ValueError as exc:
                    self._send_json(HTTPStatus.BAD_REQUEST, {"error": str(exc)})
                    return
                self._send_json(HTTPStatus.OK, tok_res)
                return

            if path == "/api/admin/invites":
                admin = self._require_admin()
                if not admin:
                    return
                try:
                    body = self._read_json()
                    inv = db.create_invite(
                        actor=admin["username"],
                        max_uses=int(body.get("max_uses", 1)),
                        expires_hours=int(body.get("expires_hours", 168)),
                        note=str(body.get("note") or ""),
                        ip=ip,
                    )
                except ValueError as exc:
                    self._send_json(HTTPStatus.BAD_REQUEST, {"error": str(exc)})
                    return
                self._send_json(HTTPStatus.OK, inv)
                return

            if path == "/api/admin/clients":
                admin = self._require_admin()
                if not admin:
                    return
                try:
                    body = self._read_json()
                    c = db.create_oauth_client(
                        actor=admin["username"],
                        name=str(body.get("name") or ""),
                        redirect_uris=str(body.get("redirect_uris") or ""),
                        ip=ip,
                    )
                except ValueError as exc:
                    self._send_json(HTTPStatus.BAD_REQUEST, {"error": str(exc)})
                    return
                self._send_json(HTTPStatus.OK, c)
                return

            if path == "/api/password/reset":
                try:
                    body = self._read_json()
                    user = db.reset_password_with_code(
                        email=str(body.get("email") or ""),
                        code=str(body.get("code") or ""),
                        new_password=str(body.get("new_password") or ""),
                        ip=ip,
                    )
                except PermissionError as exc:
                    self._send_json(HTTPStatus.FORBIDDEN, {"error": str(exc)})
                    return
                except ValueError as exc:
                    self._send_json(HTTPStatus.BAD_REQUEST, {"error": str(exc)})
                    return
                self._send_json(HTTPStatus.OK, {"ok": True, "username": user["username"]})
                return

            if path == "/api/admin/test-email":
                admin = self._require_admin()
                if not admin:
                    return
                if not settings.resend_api_key:
                    self._send_json(HTTPStatus.BAD_REQUEST, {"error": "RESEND_API_KEY 未配置"})
                    return
                try:
                    body = self._read_json()
                    to_email = str(body.get("to_email") or admin["email"] or "").strip()
                    if "@" not in to_email:
                        raise ValueError("请输入有效的收件邮箱地址")
                    cfg = db.get_config(email_enabled=True)
                    subject, html_body, text_body = build_test_email(
                        site_title=cfg["site_title"],
                        issuer=settings.issuer,
                        to_email=to_email,
                        actor=admin["username"],
                    )
                    res = send_resend_email(
                        api_key=settings.resend_api_key,
                        mail_from=settings.mail_from,
                        to_email=to_email,
                        subject=subject,
                        html_body=html_body,
                        text_body=text_body,
                    )
                except ValueError as exc:
                    self._send_json(HTTPStatus.BAD_REQUEST, {"error": str(exc)})
                    return
                except RuntimeError as exc:
                    self._send_json(HTTPStatus.BAD_GATEWAY, {"error": str(exc)})
                    return
                self._send_json(HTTPStatus.OK, {"ok": True, "id": res.get("id", ""), "to": to_email})
                return

            self._send_json(HTTPStatus.NOT_FOUND, {"error": "Not found"})

        def do_PUT(self) -> None:
            parsed = urlparse(self.path)
            path = parsed.path
            ip = self._client_ip()

            if path == "/api/me/profile":
                user = self._require_user()
                if not user:
                    return
                try:
                    body = self._read_json()
                    upd = db.update_profile(
                        user_id=user["id"],
                        display_name=str(body.get("display_name") or ""),
                        email=str(body.get("email") or ""),
                    )
                except ValueError as exc:
                    self._send_json(HTTPStatus.BAD_REQUEST, {"error": str(exc)})
                    return
                self._send_json(HTTPStatus.OK, {"user": upd})
                return

            if path == "/api/me/password":
                user = self._require_user()
                if not user:
                    return
                try:
                    body = self._read_json()
                    db.change_password(
                        user_id=user["id"],
                        old_pw=str(body.get("old_password") or ""),
                        new_pw=str(body.get("new_password") or ""),
                    )
                except PermissionError as exc:
                    self._send_json(HTTPStatus.FORBIDDEN, {"error": str(exc)})
                    return
                except ValueError as exc:
                    self._send_json(HTTPStatus.BAD_REQUEST, {"error": str(exc)})
                    return
                self._send_json(HTTPStatus.OK, {"ok": True})
                return

            if path == "/api/admin/settings":
                admin = self._require_admin()
                if not admin:
                    return
                try:
                    body = self._read_json()
                    cfg = db.update_settings(
                        admin["username"],
                        body,
                        ip=ip,
                        email_enabled=bool(settings.resend_api_key),
                    )
                except ValueError as exc:
                    self._send_json(HTTPStatus.BAD_REQUEST, {"error": str(exc)})
                    return
                self._send_json(HTTPStatus.OK, cfg)
                return

            if path == "/api/admin/user":
                admin = self._require_admin()
                if not admin:
                    return
                try:
                    body = self._read_json()
                    upd = db.update_user_admin(
                        actor=admin["username"],
                        user_id=int(body.get("id")),
                        role=str(body.get("role") or "user"),
                        status=str(body.get("status") or "active"),
                        ip=ip,
                    )
                except (ValueError, TypeError) as exc:
                    self._send_json(HTTPStatus.BAD_REQUEST, {"error": str(exc)})
                    return
                if not upd:
                    self._send_json(HTTPStatus.NOT_FOUND, {"error": "User not found"})
                    return
                self._send_json(HTTPStatus.OK, upd)
                return

            self._send_json(HTTPStatus.NOT_FOUND, {"error": "Not found"})

        def do_DELETE(self) -> None:
            parsed = urlparse(self.path)
            qs = parse_qs(parsed.query)
            ip = self._client_ip()

            if parsed.path == "/api/admin/invites":
                admin = self._require_admin()
                if not admin:
                    return
                code = (qs.get("code") or [""])[0]
                ok = db.delete_invite(admin["username"], code, ip=ip)
                self._send_json(HTTPStatus.OK if ok else HTTPStatus.NOT_FOUND, {"ok": ok})
                return

            if parsed.path == "/api/admin/user":
                admin = self._require_admin()
                if not admin:
                    return
                try:
                    uid = int((qs.get("id") or ["0"])[0])
                except ValueError:
                    uid = 0
                ok = db.delete_user_admin(admin["username"], uid, ip=ip)
                self._send_json(HTTPStatus.OK if ok else HTTPStatus.BAD_REQUEST, {"ok": ok})
                return

            if parsed.path == "/api/admin/clients":
                admin = self._require_admin()
                if not admin:
                    return
                cid = (qs.get("client_id") or [""])[0]
                ok = db.delete_oauth_client(admin["username"], cid, ip=ip)
                self._send_json(HTTPStatus.OK if ok else HTTPStatus.NOT_FOUND, {"ok": ok})
                return

            self._send_json(HTTPStatus.NOT_FOUND, {"error": "Not found"})

        def _serve_file(self, file_path: Path, content_type: str | None = None) -> None:
            data = file_path.read_bytes()
            ctype = content_type or (mimetypes.guess_type(str(file_path))[0] or "application/octet-stream")
            posix_p = file_path.as_posix()
            if "/assets/" in posix_p:
                cc = "public, max-age=31536000, immutable"
            elif "/static/" in posix_p:
                cc = "public, max-age=86400"
            else:
                cc = "no-cache"
            self.send_response(HTTPStatus.OK)
            self.send_header("Content-Type", ctype)
            self.send_header("Content-Length", str(len(data)))
            self.send_header("Cache-Control", cc)
            self.end_headers()
            if self.command != "HEAD":
                self.wfile.write(data)

        def _serve_static(self, req_path: str) -> None:
            static_root = settings.static_dir
            if not static_root.is_dir():
                self._send_bytes(HTTPStatus.OK, b"<h1>Orbital Auth Running</h1>", "text/html; charset=utf-8")
                return
            rel = req_path.lstrip("/") or "index.html"
            candidate = (static_root / rel).resolve()
            if static_root not in candidate.parents and candidate != static_root:
                self._send_json(HTTPStatus.FORBIDDEN, {"error": "Forbidden"})
                return
            if candidate.is_file():
                self._serve_file(candidate)
                return
            idx = static_root / "index.html"
            if idx.is_file() and not rel.startswith(("api/", "oauth/")):
                self._serve_file(idx, "text/html; charset=utf-8")
                return
            self._send_json(HTTPStatus.NOT_FOUND, {"error": "Not found"})

    return AuthHandler


class AuthHTTPServer(ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = True


def main() -> None:
    settings = load_settings()
    db = AuthDB(
        data_dir=settings.data_dir,
        site_title=settings.site_title,
        site_subtitle=settings.site_subtitle,
        admin_username=settings.admin_username,
        admin_email=settings.admin_email,
        admin_password=settings.admin_password,
    )
    server = AuthHTTPServer((settings.host, settings.port), make_handler(settings, db))
    print(f"[orbital-auth] listening on http://{settings.host}:{settings.port} (issuer={settings.issuer})", flush=True)
    if settings.generated_pw_notice:
        print(f"[orbital-auth] generated initial admin password: {settings.admin_password}", flush=True)

    def _shutdown(signum: int, _frame: Any) -> None:
        print(f"[orbital-auth] shutting down ({signum})...", flush=True)
        threading.Thread(target=server.shutdown, daemon=True).start()

    signal.signal(signal.SIGTERM, _shutdown)
    signal.signal(signal.SIGINT, _shutdown)
    try:
        server.serve_forever()
    finally:
        server.server_close()


if __name__ == "__main__":
    main()
