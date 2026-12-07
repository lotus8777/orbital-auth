"""Thread-safe SQLite storage for Orbital Auth SSO."""

from __future__ import annotations

import hashlib
import re
import secrets
import sqlite3
import threading
import time
from pathlib import Path
from typing import Any

from server.config import hash_password, sign_hs256_jwt, verify_password


USERNAME_RE = re.compile(r"^[a-zA-Z0-9][a-zA-Z0-9_-]{2,23}$")
EMAIL_RE = re.compile(r"^[^@\s]+@[^@\s]+\.[^@\s]+$")
SESSION_IDLE_TTL_SEC = 30 * 60.0
SESSION_TOUCH_INTERVAL_SEC = 30.0
SESSION_COOKIE_MAX_AGE = 12 * 3600
SESSION_TTL_SEC = SESSION_IDLE_TTL_SEC
OAUTH_CODE_TTL_SEC = 300.0
OAUTH_TOKEN_TTL_SEC = 7 * 86400.0


def _sha256(raw: str) -> str:
    return hashlib.sha256(raw.encode("utf-8")).hexdigest()


class AuthDB:
    """SQLite WAL store for users, sessions, invites, OAuth2 clients, and audit logs."""

    def __init__(
        self,
        data_dir: Path,
        site_title: str,
        site_subtitle: str,
        admin_username: str,
        admin_email: str,
        admin_password: str,
    ) -> None:
        self.data_dir = data_dir
        self.data_dir.mkdir(parents=True, exist_ok=True)
        self.db_path = self.data_dir / "auth.db"
        self._lock = threading.RLock()
        self._conn = sqlite3.connect(str(self.db_path), check_same_thread=False)
        self._conn.row_factory = sqlite3.Row
        self._conn.execute("PRAGMA journal_mode=WAL;")
        self._conn.execute("PRAGMA synchronous=NORMAL;")
        self._conn.execute("PRAGMA busy_timeout=5000;")
        self._init_schema(site_title, site_subtitle, admin_username, admin_email, admin_password)

    def _init_schema(
        self,
        site_title: str,
        site_subtitle: str,
        admin_username: str,
        admin_email: str,
        admin_password: str,
    ) -> None:
        now = time.time()
        with self._lock:
            self._conn.executescript(
                """
                CREATE TABLE IF NOT EXISTS settings (
                    key TEXT PRIMARY KEY,
                    value TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS users (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    username TEXT NOT NULL UNIQUE COLLATE NOCASE,
                    email TEXT NOT NULL UNIQUE COLLATE NOCASE,
                    display_name TEXT DEFAULT '',
                    password_hash TEXT NOT NULL,
                    role TEXT DEFAULT 'user',
                    status TEXT DEFAULT 'active',
                    email_verified INTEGER DEFAULT 0,
                    created_at REAL DEFAULT 0,
                    last_login_at REAL DEFAULT 0
                );

                CREATE TABLE IF NOT EXISTS sessions (
                    token_hash TEXT PRIMARY KEY,
                    user_id INTEGER NOT NULL,
                    created_at REAL DEFAULT 0,
                    last_activity_at REAL DEFAULT 0,
                    expires_at REAL DEFAULT 0,
                    user_agent TEXT DEFAULT '',
                    ip TEXT DEFAULT ''
                );
                CREATE INDEX IF NOT EXISTS idx_sessions_user ON sessions(user_id);

                CREATE TABLE IF NOT EXISTS invites (
                    code TEXT PRIMARY KEY,
                    created_by TEXT DEFAULT '',
                    max_uses INTEGER DEFAULT 1,
                    uses INTEGER DEFAULT 0,
                    expires_at REAL DEFAULT 0,
                    note TEXT DEFAULT '',
                    created_at REAL DEFAULT 0
                );

                CREATE TABLE IF NOT EXISTS oauth_clients (
                    client_id TEXT PRIMARY KEY,
                    client_secret TEXT NOT NULL,
                    name TEXT NOT NULL,
                    redirect_uris TEXT NOT NULL,
                    created_at REAL DEFAULT 0
                );

                CREATE TABLE IF NOT EXISTS oauth_codes (
                    code TEXT PRIMARY KEY,
                    client_id TEXT NOT NULL,
                    user_id INTEGER NOT NULL,
                    redirect_uri TEXT NOT NULL,
                    scope TEXT DEFAULT 'openid profile email',
                    expires_at REAL DEFAULT 0,
                    used INTEGER DEFAULT 0
                );

                CREATE TABLE IF NOT EXISTS oauth_tokens (
                    token_hash TEXT PRIMARY KEY,
                    user_id INTEGER NOT NULL,
                    client_id TEXT NOT NULL,
                    scope TEXT DEFAULT 'openid profile email',
                    expires_at REAL DEFAULT 0
                );

                CREATE TABLE IF NOT EXISTS audit_logs (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    ts REAL NOT NULL,
                    actor TEXT NOT NULL,
                    action TEXT NOT NULL,
                    detail TEXT DEFAULT '',
                    ip TEXT DEFAULT ''
                );

                CREATE TABLE IF NOT EXISTS email_codes (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    email TEXT NOT NULL COLLATE NOCASE,
                    purpose TEXT NOT NULL,
                    code_hash TEXT NOT NULL,
                    expires_at REAL NOT NULL,
                    used INTEGER DEFAULT 0,
                    created_at REAL NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_email_codes_lookup
                    ON email_codes(email, purpose, created_at);
                """
            )
            user_cols = {
                r["name"] for r in self._conn.execute("PRAGMA table_info(users)").fetchall()
            }
            if "email_verified" not in user_cols:
                self._conn.execute("ALTER TABLE users ADD COLUMN email_verified INTEGER DEFAULT 0")
            sess_cols = {
                r["name"] for r in self._conn.execute("PRAGMA table_info(sessions)").fetchall()
            }
            if "last_activity_at" not in sess_cols:
                self._conn.execute("ALTER TABLE sessions ADD COLUMN last_activity_at REAL DEFAULT 0")
            self._conn.execute(
                "UPDATE sessions SET last_activity_at = created_at WHERE last_activity_at <= 0"
            )
            now_ts = time.time()
            self._conn.execute(
                """
                UPDATE sessions
                SET expires_at = CASE
                    WHEN last_activity_at > 0 THEN last_activity_at + ?
                    ELSE created_at + ?
                END
                WHERE expires_at > ?
                """,
                (SESSION_IDLE_TTL_SEC, SESSION_IDLE_TTL_SEC, now_ts + SESSION_IDLE_TTL_SEC),
            )
            self._conn.execute("DELETE FROM sessions WHERE expires_at <= ?", (now_ts,))
            defaults = {
                "site_title": site_title,
                "site_subtitle": site_subtitle,
                "registration_mode": "invite",
                "require_email_verify": "1",
            }
            for k, v in defaults.items():
                self._conn.execute(
                    "INSERT OR IGNORE INTO settings (key, value) VALUES (?, ?)",
                    (k, v),
                )

            # Seed initial admin if no admin exists
            admin_exists = self._conn.execute(
                "SELECT id FROM users WHERE role = 'admin' LIMIT 1"
            ).fetchone()
            if not admin_exists:
                self._conn.execute(
                    """
                    INSERT OR IGNORE INTO users (username, email, display_name, password_hash, role, status, created_at)
                    VALUES (?, ?, ?, ?, 'admin', 'active', ?)
                    """,
                    (
                        admin_username,
                        admin_email.lower(),
                        admin_username,
                        hash_password(admin_password),
                        now,
                    ),
                )

            # Seed built-in OAuth client for pulse.1x2y.uk
            pulse_client = self._conn.execute(
                "SELECT client_id FROM oauth_clients WHERE client_id = 'pulse'"
            ).fetchone()
            if not pulse_client:
                self._conn.execute(
                    """
                    INSERT INTO oauth_clients (client_id, client_secret, name, redirect_uris, created_at)
                    VALUES (?, ?, ?, ?, ?)
                    """,
                    (
                        "pulse",
                        secrets.token_hex(24),
                        "VPS Pulse Telemetry",
                        "https://pulse.1x2y.uk/",
                        now,
                    ),
                )
            self._conn.commit()

    def _audit(self, actor: str, action: str, detail: str = "", ip: str = "") -> None:
        self._conn.execute(
            "INSERT INTO audit_logs (ts, actor, action, detail, ip) VALUES (?, ?, ?, ?, ?)",
            (time.time(), actor, action, detail[:500], ip),
        )

    @staticmethod
    def _user_dto(row: sqlite3.Row) -> dict[str, Any]:
        return {
            "id": int(row["id"]),
            "username": row["username"],
            "email": row["email"],
            "display_name": row["display_name"] or row["username"],
            "role": row["role"],
            "status": row["status"],
            "email_verified": bool(row["email_verified"]) if "email_verified" in row.keys() else False,
            "created_at": row["created_at"],
            "last_login_at": row["last_login_at"],
        }

    def get_config(self, email_enabled: bool = False) -> dict[str, Any]:
        with self._lock:
            rows = self._conn.execute("SELECT key, value FROM settings").fetchall()
            cfg = {r["key"]: r["value"] for r in rows}
            return {
                "site_title": cfg.get("site_title", "1x2y ID"),
                "site_subtitle": cfg.get("site_subtitle", "Unified Identity & SSO Hub"),
                "registration_mode": cfg.get("registration_mode", "invite"),
                "require_email_verify": cfg.get("require_email_verify", "1") == "1",
                "email_enabled": bool(email_enabled),
            }

    def update_settings(
        self,
        actor: str,
        payload: dict[str, Any],
        ip: str = "",
        email_enabled: bool = False,
    ) -> dict[str, Any]:
        with self._lock:
            mode = payload.get("registration_mode")
            if mode in ("open", "invite", "closed"):
                self._conn.execute(
                    "INSERT OR REPLACE INTO settings (key, value) VALUES ('registration_mode', ?)",
                    (mode,),
                )
                self._audit(actor, "update_registration_mode", mode, ip)
            if "require_email_verify" in payload:
                flag = "1" if bool(payload["require_email_verify"]) else "0"
                self._conn.execute(
                    "INSERT OR REPLACE INTO settings (key, value) VALUES ('require_email_verify', ?)",
                    (flag,),
                )
                self._audit(actor, "update_email_verify", flag, ip)
            for key in ("site_title", "site_subtitle"):
                if key in payload and isinstance(payload[key], str) and payload[key].strip():
                    self._conn.execute(
                        "INSERT OR REPLACE INTO settings (key, value) VALUES (?, ?)",
                        (key, payload[key].strip()),
                    )
            self._conn.commit()
        return self.get_config(email_enabled=email_enabled)

    def issue_email_code(
        self,
        email: str,
        purpose: str,
        ttl_sec: int = 600,
        cooldown_sec: int = 60,
    ) -> str:
        email = email.strip().lower()
        if not EMAIL_RE.match(email):
            raise ValueError("请输入有效的邮箱地址")
        if purpose not in ("register", "reset"):
            raise ValueError("不支持的验证码类型")

        now = time.time()
        with self._lock:
            if purpose == "register":
                mode = self.get_config()["registration_mode"]
                if mode == "closed":
                    raise PermissionError("当前已关闭新用户注册")
                dup = self._conn.execute(
                    "SELECT id FROM users WHERE email = ?",
                    (email,),
                ).fetchone()
                if dup:
                    raise ValueError("该邮箱已注册")
            else:
                user = self._conn.execute(
                    "SELECT id, status FROM users WHERE email = ?",
                    (email,),
                ).fetchone()
                if not user:
                    raise ValueError("该邮箱未注册任何账号")
                if user["status"] != "active":
                    raise PermissionError("账号已被禁用")

            recent = self._conn.execute(
                """
                SELECT created_at FROM email_codes
                WHERE email = ? AND purpose = ? AND created_at > ?
                ORDER BY created_at DESC LIMIT 1
                """,
                (email, purpose, now - cooldown_sec),
            ).fetchone()
            if recent:
                wait_sec = max(1, int(cooldown_sec - (now - float(recent["created_at"]))))
                raise ValueError(f"发送过于频繁，请 {wait_sec} 秒后再试")

            code = f"{secrets.randbelow(1000000):06d}"
            self._conn.execute(
                "UPDATE email_codes SET used = 1 WHERE email = ? AND purpose = ? AND used = 0",
                (email, purpose),
            )
            self._conn.execute(
                """
                INSERT INTO email_codes (email, purpose, code_hash, expires_at, used, created_at)
                VALUES (?, ?, ?, ?, 0, ?)
                """,
                (email, purpose, _sha256(f"{email}:{purpose}:{code}"), now + ttl_sec, now),
            )
            self._conn.commit()
            return code

    def _consume_email_code_locked(self, email: str, purpose: str, code: str, now: float) -> None:
        cleaned = code.strip()
        if len(cleaned) != 6 or not cleaned.isdigit():
            raise ValueError("请输入 6 位数字邮箱验证码")
        code_hash = _sha256(f"{email}:{purpose}:{cleaned}")
        row = self._conn.execute(
            """
            SELECT id, expires_at FROM email_codes
            WHERE email = ? AND purpose = ? AND code_hash = ? AND used = 0
            ORDER BY id DESC LIMIT 1
            """,
            (email, purpose, code_hash),
        ).fetchone()
        if not row or float(row["expires_at"]) < now:
            raise ValueError("邮箱验证码无效或已过期")
        self._conn.execute("UPDATE email_codes SET used = 1 WHERE id = ?", (row["id"],))

    def register_user(
        self,
        username: str,
        email: str,
        password: str,
        display_name: str = "",
        invite_code: str = "",
        ip: str = "",
        email_code: str = "",
        enforce_email_verify: bool = False,
    ) -> dict[str, Any]:
        username = username.strip()
        email = email.strip().lower()
        display_name = display_name.strip() or username
        invite_code = invite_code.strip()

        if not USERNAME_RE.match(username):
            raise ValueError("Username must be 3-24 chars (letters, numbers, _ or -)")
        if not EMAIL_RE.match(email):
            raise ValueError("Invalid email address")
        if len(password) < 6 or len(password) > 128:
            raise ValueError("Password must be 6-128 characters")

        now = time.time()
        with self._lock:
            cfg = self.get_config()
            mode = cfg["registration_mode"]
            if mode == "closed":
                raise PermissionError("Registration is currently closed")

            if mode == "invite":
                if not invite_code:
                    raise PermissionError("Invite code is required")
                inv = self._conn.execute(
                    "SELECT * FROM invites WHERE code = ? COLLATE NOCASE",
                    (invite_code,),
                ).fetchone()
                if not inv:
                    raise PermissionError("Invalid invite code")
                if inv["expires_at"] > 0 and inv["expires_at"] < now:
                    raise PermissionError("Invite code has expired")
                if inv["max_uses"] > 0 and inv["uses"] >= inv["max_uses"]:
                    raise PermissionError("Invite code has reached max uses")

            dup = self._conn.execute(
                "SELECT id FROM users WHERE username = ? OR email = ?",
                (username, email),
            ).fetchone()
            if dup:
                raise ValueError("Username or email already exists")

            require_verify = bool(enforce_email_verify and cfg.get("require_email_verify"))
            if require_verify:
                self._consume_email_code_locked(email, "register", email_code, now)

            if mode == "invite":
                self._conn.execute(
                    "UPDATE invites SET uses = uses + 1 WHERE code = ? COLLATE NOCASE",
                    (invite_code,),
                )

            cur = self._conn.execute(
                """
                INSERT INTO users (username, email, display_name, password_hash, role, status, email_verified, created_at)
                VALUES (?, ?, ?, ?, 'user', 'active', ?, ?)
                """,
                (username, email, display_name, hash_password(password), 1 if require_verify else 0, now),
            )
            uid = cur.lastrowid
            self._audit(username, "register", f"mode={mode} invite={invite_code or '-'}", ip)
            self._conn.commit()
            row = self._conn.execute("SELECT * FROM users WHERE id = ?", (uid,)).fetchone()
            return self._user_dto(row)

    def reset_password_with_code(
        self,
        email: str,
        code: str,
        new_password: str,
        ip: str = "",
    ) -> dict[str, Any]:
        email = email.strip().lower()
        if not EMAIL_RE.match(email):
            raise ValueError("请输入有效的邮箱地址")
        if len(new_password) < 6 or len(new_password) > 128:
            raise ValueError("新密码长度需在 6 到 128 位之间")

        now = time.time()
        with self._lock:
            row = self._conn.execute(
                "SELECT * FROM users WHERE email = ?",
                (email,),
            ).fetchone()
            if not row:
                raise ValueError("该邮箱未注册任何账号")
            if row["status"] != "active":
                raise PermissionError("账号已被禁用")

            self._consume_email_code_locked(email, "reset", code, now)
            self._conn.execute(
                "UPDATE users SET password_hash = ?, email_verified = 1 WHERE id = ?",
                (hash_password(new_password), row["id"]),
            )
            self._conn.execute("DELETE FROM sessions WHERE user_id = ?", (row["id"],))
            self._audit(row["username"], "reset_password", "via=email_code", ip)
            self._conn.commit()
            updated = self._conn.execute("SELECT * FROM users WHERE id = ?", (row["id"],)).fetchone()
            return self._user_dto(updated)

    def authenticate(
        self,
        login: str,
        password: str,
        user_agent: str = "",
        ip: str = "",
    ) -> tuple[str, dict[str, Any]] | None:
        login = login.strip()
        if not login or not password:
            return None
        now = time.time()
        with self._lock:
            row = self._conn.execute(
                "SELECT * FROM users WHERE username = ? OR email = ? LIMIT 1",
                (login, login.lower()),
            ).fetchone()
            if not row or not verify_password(password, row["password_hash"]):
                return None
            if row["status"] != "active":
                raise PermissionError("Account is disabled")

            raw_token = secrets.token_urlsafe(36)
            token_hash = _sha256(raw_token)
            self._conn.execute(
                """
                INSERT INTO sessions (token_hash, user_id, created_at, last_activity_at, expires_at, user_agent, ip)
                VALUES (?, ?, ?, ?, ?, ?, ?)
                """,
                (
                    token_hash,
                    row["id"],
                    now,
                    now,
                    now + SESSION_IDLE_TTL_SEC,
                    user_agent[:240],
                    ip,
                ),
            )
            self._conn.execute("UPDATE users SET last_login_at = ? WHERE id = ?", (now, row["id"]))
            self._audit(row["username"], "login", "session issued", ip)
            self._conn.commit()
            updated = self._conn.execute("SELECT * FROM users WHERE id = ?", (row["id"],)).fetchone()
            return raw_token, self._user_dto(updated)

    def verify_session(self, raw_token: str | None, touch: bool = True) -> dict[str, Any] | None:
        if not raw_token:
            return None
        now = time.time()
        th = _sha256(raw_token)
        with self._lock:
            row = self._conn.execute(
                """
                SELECT s.expires_at AS sess_expires_at,
                       s.last_activity_at AS sess_last_activity_at,
                       u.*
                FROM sessions s
                JOIN users u ON u.id = s.user_id
                WHERE s.token_hash = ? AND u.status = 'active'
                LIMIT 1
                """,
                (th,),
            ).fetchone()
            if not row:
                return None
            if float(row["sess_expires_at"] or 0.0) <= now:
                self._conn.execute("DELETE FROM sessions WHERE token_hash = ?", (th,))
                self._conn.commit()
                return None
            if touch and (now - float(row["sess_last_activity_at"] or 0.0) >= SESSION_TOUCH_INTERVAL_SEC):
                self._conn.execute(
                    "UPDATE sessions SET last_activity_at = ?, expires_at = ? WHERE token_hash = ?",
                    (now, now + SESSION_IDLE_TTL_SEC, th),
                )
                self._conn.commit()
            return self._user_dto(row)

    def revoke_session(self, raw_token: str | None, ip: str = "") -> None:
        if not raw_token:
            return
        th = _sha256(raw_token)
        with self._lock:
            self._conn.execute("DELETE FROM sessions WHERE token_hash = ?", (th,))
            self._conn.commit()

    def update_profile(self, user_id: int, display_name: str, email: str) -> dict[str, Any]:
        display_name = display_name.strip()
        email = email.strip().lower()
        if not display_name or len(display_name) > 40:
            raise ValueError("Invalid display name")
        if not EMAIL_RE.match(email):
            raise ValueError("Invalid email")
        with self._lock:
            dup = self._conn.execute(
                "SELECT id FROM users WHERE email = ? AND id != ?",
                (email, user_id),
            ).fetchone()
            if dup:
                raise ValueError("Email already in use")
            self._conn.execute(
                "UPDATE users SET display_name = ?, email = ? WHERE id = ?",
                (display_name, email, user_id),
            )
            self._conn.commit()
            row = self._conn.execute("SELECT * FROM users WHERE id = ?", (user_id,)).fetchone()
            return self._user_dto(row)

    def change_password(self, user_id: int, old_pw: str, new_pw: str) -> None:
        if len(new_pw) < 6 or len(new_pw) > 128:
            raise ValueError("New password must be 6-128 characters")
        with self._lock:
            row = self._conn.execute("SELECT * FROM users WHERE id = ?", (user_id,)).fetchone()
            if not row or not verify_password(old_pw, row["password_hash"]):
                raise PermissionError("Current password is incorrect")
            self._conn.execute(
                "UPDATE users SET password_hash = ? WHERE id = ?",
                (hash_password(new_pw), user_id),
            )
            self._audit(row["username"], "change_password", "", "")
            self._conn.commit()

    def create_invite(
        self,
        actor: str,
        max_uses: int = 1,
        expires_hours: int = 168,
        note: str = "",
        ip: str = "",
    ) -> dict[str, Any]:
        code = secrets.token_hex(4).upper()
        now = time.time()
        exp = now + expires_hours * 3600.0 if expires_hours > 0 else 0.0
        with self._lock:
            self._conn.execute(
                """
                INSERT INTO invites (code, created_by, max_uses, uses, expires_at, note, created_at)
                VALUES (?, ?, ?, 0, ?, ?, ?)
                """,
                (code, actor, max(0, int(max_uses)), exp, note.strip()[:120], now),
            )
            self._audit(actor, "create_invite", f"{code} max={max_uses}", ip)
            self._conn.commit()
            row = self._conn.execute("SELECT * FROM invites WHERE code = ?", (code,)).fetchone()
            return dict(row)

    def delete_invite(self, actor: str, code: str, ip: str = "") -> bool:
        with self._lock:
            cur = self._conn.execute("DELETE FROM invites WHERE code = ?", (code.strip(),))
            if cur.rowcount:
                self._audit(actor, "delete_invite", code.strip(), ip)
            self._conn.commit()
            return cur.rowcount > 0

    def update_user_admin(self, actor: str, user_id: int, role: str, status: str, ip: str = "") -> dict[str, Any] | None:
        if role not in ("user", "admin") or status not in ("active", "disabled"):
            raise ValueError("Invalid role or status")
        with self._lock:
            row = self._conn.execute("SELECT * FROM users WHERE id = ?", (user_id,)).fetchone()
            if not row:
                return None
            self._conn.execute(
                "UPDATE users SET role = ?, status = ? WHERE id = ?",
                (role, status, user_id),
            )
            if status == "disabled":
                self._conn.execute("DELETE FROM sessions WHERE user_id = ?", (user_id,))
            self._audit(actor, "update_user", f"{row['username']} role={role} status={status}", ip)
            self._conn.commit()
            updated = self._conn.execute("SELECT * FROM users WHERE id = ?", (user_id,)).fetchone()
            return self._user_dto(updated)

    def delete_user_admin(self, actor: str, user_id: int, ip: str = "") -> bool:
        with self._lock:
            row = self._conn.execute("SELECT username, role FROM users WHERE id = ?", (user_id,)).fetchone()
            if not row or row["username"] == actor:
                return False
            self._conn.execute("DELETE FROM sessions WHERE user_id = ?", (user_id,))
            self._conn.execute("DELETE FROM oauth_tokens WHERE user_id = ?", (user_id,))
            cur = self._conn.execute("DELETE FROM users WHERE id = ?", (user_id,))
            if cur.rowcount:
                self._audit(actor, "delete_user", row["username"], ip)
            self._conn.commit()
            return cur.rowcount > 0

    def create_oauth_client(self, actor: str, name: str, redirect_uris: str, ip: str = "") -> dict[str, Any]:
        name = name.strip()
        redirect_uris = redirect_uris.strip()
        if not name or not redirect_uris:
            raise ValueError("Client name and redirect URIs are required")
        cid = f"app_{secrets.token_hex(4)}"
        csec = secrets.token_hex(24)
        now = time.time()
        with self._lock:
            self._conn.execute(
                """
                INSERT INTO oauth_clients (client_id, client_secret, name, redirect_uris, created_at)
                VALUES (?, ?, ?, ?, ?)
                """,
                (cid, csec, name, redirect_uris, now),
            )
            self._audit(actor, "create_oauth_client", f"{cid} ({name})", ip)
            self._conn.commit()
            row = self._conn.execute("SELECT * FROM oauth_clients WHERE client_id = ?", (cid,)).fetchone()
            return dict(row)

    def delete_oauth_client(self, actor: str, client_id: str, ip: str = "") -> bool:
        with self._lock:
            cur = self._conn.execute("DELETE FROM oauth_clients WHERE client_id = ?", (client_id.strip(),))
            if cur.rowcount:
                self._audit(actor, "delete_oauth_client", client_id.strip(), ip)
            self._conn.commit()
            return cur.rowcount > 0

    def get_oauth_client(self, client_id: str) -> dict[str, Any] | None:
        with self._lock:
            row = self._conn.execute(
                "SELECT client_id, name, redirect_uris, created_at FROM oauth_clients WHERE client_id = ?",
                (client_id,),
            ).fetchone()
            return dict(row) if row else None

    def is_allowed_redirect(self, url: str) -> bool:
        if not url:
            return False
        if url.startswith("/") and not url.startswith("//"):
            return True
        from urllib.parse import urlparse

        parsed = urlparse(url)
        if parsed.scheme != "https" or not parsed.netloc:
            return False
        host = parsed.hostname or ""
        if host == "1x2y.uk" or host.endswith(".1x2y.uk"):
            return True
        with self._lock:
            clients = self._conn.execute("SELECT redirect_uris FROM oauth_clients").fetchall()
            for c in clients:
                for allowed in str(c["redirect_uris"]).split(","):
                    allowed = allowed.strip()
                    if allowed and url.startswith(allowed):
                        return True
        return False

    def create_oauth_code(self, client_id: str, user_id: int, redirect_uri: str, scope: str = "openid profile email") -> str:
        with self._lock:
            c = self._conn.execute("SELECT * FROM oauth_clients WHERE client_id = ?", (client_id,)).fetchone()
            if not c:
                raise ValueError("Unknown client_id")
            allowed = [u.strip() for u in str(c["redirect_uris"]).split(",") if u.strip()]
            if not any(redirect_uri.startswith(a) for a in allowed):
                raise ValueError("Invalid redirect_uri")
            code = secrets.token_urlsafe(24)
            self._conn.execute(
                """
                INSERT INTO oauth_codes (code, client_id, user_id, redirect_uri, scope, expires_at, used)
                VALUES (?, ?, ?, ?, ?, ?, 0)
                """,
                (code, client_id, user_id, redirect_uri, scope, time.time() + OAUTH_CODE_TTL_SEC),
            )
            self._conn.commit()
            return code

    def exchange_oauth_code(
        self,
        code: str,
        client_id: str,
        client_secret: str,
        redirect_uri: str,
        issuer: str,
        jwt_secret: str,
    ) -> dict[str, Any]:
        now = time.time()
        with self._lock:
            client = self._conn.execute("SELECT * FROM oauth_clients WHERE client_id = ?", (client_id,)).fetchone()
            if not client or client["client_secret"] != client_secret:
                raise PermissionError("Invalid client credentials")
            row = self._conn.execute("SELECT * FROM oauth_codes WHERE code = ?", (code,)).fetchone()
            if not row or row["used"] or row["expires_at"] < now or row["client_id"] != client_id:
                raise PermissionError("Invalid or expired authorization code")
            if redirect_uri and row["redirect_uri"] != redirect_uri:
                raise PermissionError("redirect_uri mismatch")
            self._conn.execute("UPDATE oauth_codes SET used = 1 WHERE code = ?", (code,))

            user = self._conn.execute("SELECT * FROM users WHERE id = ?", (row["user_id"],)).fetchone()
            if not user or user["status"] != "active":
                raise PermissionError("User inactive")

            access_token = secrets.token_urlsafe(32)
            self._conn.execute(
                """
                INSERT INTO oauth_tokens (token_hash, user_id, client_id, scope, expires_at)
                VALUES (?, ?, ?, ?, ?)
                """,
                (_sha256(access_token), user["id"], client_id, row["scope"], now + OAUTH_TOKEN_TTL_SEC),
            )
            self._conn.commit()

            id_token = sign_hs256_jwt(
                {
                    "iss": issuer,
                    "sub": str(user["id"]),
                    "aud": client_id,
                    "exp": int(now + 3600),
                    "preferred_username": user["username"],
                    "name": user["display_name"] or user["username"],
                    "email": user["email"],
                    "role": user["role"],
                },
                jwt_secret,
            )
            return {
                "access_token": access_token,
                "token_type": "Bearer",
                "expires_in": int(OAUTH_TOKEN_TTL_SEC),
                "id_token": id_token,
                "scope": row["scope"],
            }

    def verify_oauth_token(self, raw_token: str | None) -> dict[str, Any] | None:
        if not raw_token:
            return None
        now = time.time()
        with self._lock:
            row = self._conn.execute(
                """
                SELECT u.*
                FROM oauth_tokens t
                JOIN users u ON u.id = t.user_id
                WHERE t.token_hash = ? AND t.expires_at > ? AND u.status = 'active'
                LIMIT 1
                """,
                (_sha256(raw_token), now),
            ).fetchone()
            return self._user_dto(row) if row else None

    def get_admin_overview(self, email_enabled: bool = False) -> dict[str, Any]:
        with self._lock:
            cfg = self.get_config(email_enabled=email_enabled)
            users = [
                self._user_dto(r)
                for r in self._conn.execute("SELECT * FROM users ORDER BY id ASC").fetchall()
            ]
            invites = [
                dict(r)
                for r in self._conn.execute("SELECT * FROM invites ORDER BY created_at DESC").fetchall()
            ]
            clients = [
                dict(r)
                for r in self._conn.execute("SELECT * FROM oauth_clients ORDER BY created_at ASC").fetchall()
            ]
            logs = [
                dict(r)
                for r in self._conn.execute("SELECT * FROM audit_logs ORDER BY id DESC LIMIT 40").fetchall()
            ]
            return {
                "config": cfg,
                "users": users,
                "invites": invites,
                "clients": clients,
                "audit_logs": logs,
            }
