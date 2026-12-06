"""Configuration and password/JWT helpers for Orbital Auth."""

from __future__ import annotations

import base64
import hashlib
import hmac
import json
import os
import secrets
import time
from dataclasses import dataclass
from pathlib import Path
from typing import Any


BASE_DIR = Path(__file__).resolve().parent.parent


def _load_dotenv(dotenv_path: Path) -> None:
    if not dotenv_path.is_file():
        return
    try:
        for raw_line in dotenv_path.read_text(encoding="utf-8").splitlines():
            line = raw_line.strip()
            if not line or line.startswith("#") or "=" not in line:
                continue
            key, val = line.split("=", 1)
            key = key.strip()
            val = val.strip()
            if len(val) >= 2 and (
                (val.startswith('"') and val.endswith('"'))
                or (val.startswith("'") and val.endswith("'"))
            ):
                val = val[1:-1]
            if key and key not in os.environ:
                os.environ[key] = val
    except OSError:
        pass


def hash_password(password: str, salt: bytes | None = None) -> str:
    salt_bytes = salt or secrets.token_bytes(16)
    if hasattr(hashlib, "scrypt"):
        digest = hashlib.scrypt(
            password.encode("utf-8"),
            salt=salt_bytes,
            n=16384,
            r=8,
            p=1,
            dklen=32,
        )
        return f"scrypt${salt_bytes.hex()}${digest.hex()}"
    digest = hashlib.pbkdf2_hmac("sha256", password.encode("utf-8"), salt_bytes, 120000, dklen=32)
    return f"pbkdf2${salt_bytes.hex()}${digest.hex()}"


def verify_password(password: str, stored_hash: str) -> bool:
    if not stored_hash:
        return False
    parts = stored_hash.split("$")
    if len(parts) == 4 and parts[0] == "pbkdf2_sha256":
        try:
            iterations = int(parts[1])
            salt_str = parts[2]
            expected_hex = parts[3]
            if iterations < 1000 or iterations > 2000000:
                return False
            actual_hex = hashlib.pbkdf2_hmac(
                "sha256",
                password.encode("utf-8"),
                salt_str.encode("utf-8"),
                iterations,
            ).hex()
            return hmac.compare_digest(actual_hex, expected_hex)
        except (ValueError, TypeError):
            return False
    try:
        algo, salt_hex, digest_hex = stored_hash.split("$", 2)
        salt_bytes = bytes.fromhex(salt_hex)
        expected = bytes.fromhex(digest_hex)
    except (ValueError, TypeError):
        return False
    if algo == "scrypt" and hasattr(hashlib, "scrypt"):
        actual = hashlib.scrypt(
            password.encode("utf-8"),
            salt=salt_bytes,
            n=16384,
            r=8,
            p=1,
            dklen=len(expected),
        )
    elif algo == "pbkdf2":
        actual = hashlib.pbkdf2_hmac("sha256", password.encode("utf-8"), salt_bytes, 120000, dklen=len(expected))
    else:
        return False
    return hmac.compare_digest(actual, expected)


def _b64url(data: bytes) -> str:
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode("ascii")


def sign_hs256_jwt(claims: dict[str, Any], secret: str) -> str:
    header = _b64url(json.dumps({"alg": "HS256", "typ": "JWT"}, separators=(",", ":")).encode("utf-8"))
    now = int(time.time())
    payload_obj = {"iat": now, **claims}
    payload = _b64url(json.dumps(payload_obj, separators=(",", ":")).encode("utf-8"))
    signing_input = f"{header}.{payload}".encode("ascii")
    sig = hmac.new(secret.encode("utf-8"), signing_input, hashlib.sha256).digest()
    return f"{header}.{payload}.{_b64url(sig)}"


@dataclass
class Settings:
    host: str
    port: int
    data_dir: Path
    static_dir: Path
    cookie_domain: str
    cookie_name: str
    issuer: str
    jwt_secret: str
    admin_username: str
    admin_email: str
    admin_password: str
    site_title: str
    site_subtitle: str
    resend_api_key: str = ""
    mail_from: str = "1x2y ID <noreply@1x2y.uk>"
    generated_pw_notice: bool = False


def load_settings() -> Settings:
    _load_dotenv(BASE_DIR / ".env")

    host = os.environ.get("HOST", "127.0.0.1").strip() or "127.0.0.1"
    port = int(os.environ.get("PORT", "3090"))

    raw_data = os.environ.get("DATA_DIR", str(BASE_DIR / "data"))
    data_dir = Path(raw_data)
    if not data_dir.is_absolute():
        data_dir = (BASE_DIR / data_dir).resolve()

    raw_static = os.environ.get("STATIC_DIR", str(BASE_DIR / "frontend" / "dist"))
    static_dir = Path(raw_static)
    if not static_dir.is_absolute():
        static_dir = (BASE_DIR / static_dir).resolve()

    cookie_domain = os.environ.get("COOKIE_DOMAIN", "").strip()
    cookie_name = os.environ.get("COOKIE_NAME", "orbital_sso").strip() or "orbital_sso"
    issuer = os.environ.get("ISSUER", f"http://{host}:{port}").strip().rstrip("/")
    jwt_secret = os.environ.get("JWT_SECRET", "").strip() or secrets.token_hex(32)

    admin_username = os.environ.get("ADMIN_USERNAME", "lotus8777").strip() or "lotus8777"
    admin_email = os.environ.get("ADMIN_EMAIL", "lotus8777@gmail.com").strip() or "lotus8777@gmail.com"
    admin_password = os.environ.get("ADMIN_PASSWORD", "").strip()
    gen_pw = False
    if not admin_password:
        admin_password = secrets.token_urlsafe(12)
        gen_pw = True

    site_title = os.environ.get("SITE_TITLE", "1x2y ID").strip() or "1x2y ID"
    site_subtitle = (
        os.environ.get("SITE_SUBTITLE", "Unified Identity & SSO Hub").strip()
        or "Unified Identity & SSO Hub"
    )
    resend_api_key = os.environ.get("RESEND_API_KEY", "").strip()
    mail_from = (
        os.environ.get("MAIL_FROM", "1x2y ID <noreply@1x2y.uk>").strip()
        or "1x2y ID <noreply@1x2y.uk>"
    )

    return Settings(
        host=host,
        port=port,
        data_dir=data_dir,
        static_dir=static_dir,
        cookie_domain=cookie_domain,
        cookie_name=cookie_name,
        issuer=issuer,
        jwt_secret=jwt_secret,
        admin_username=admin_username,
        admin_email=admin_email,
        admin_password=admin_password,
        site_title=site_title,
        site_subtitle=site_subtitle,
        resend_api_key=resend_api_key,
        mail_from=mail_from,
        generated_pw_notice=gen_pw,
    )
