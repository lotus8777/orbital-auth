#!/usr/bin/env bash
set -euo pipefail

APP_DIR="/opt/orbital-auth"
PUBLISH_DIR="${APP_DIR}/publish"
SERVICE_NAME="orbital-auth"

if [[ $EUID -ne 0 ]]; then
  echo "Please run as root." >&2
  exit 1
fi

mkdir -p "${APP_DIR}/data" "${PUBLISH_DIR}"

if [[ ! -f "${APP_DIR}/.env" ]]; then
  JWT_SECRET=$(openssl rand -hex 32)
  ADMIN_PASSWORD=$(openssl rand -base64 16 | tr -dc 'A-Za-z0-9' | head -c 16)
  cat > "${APP_DIR}/.env" <<EOF
HOST=127.0.0.1
PORT=3090
DATA_DIR=${APP_DIR}/data
COOKIE_DOMAIN=.1x2y.uk
COOKIE_NAME=orbital_sso
ISSUER=https://auth.1x2y.uk
JWT_SECRET=${JWT_SECRET}
ADMIN_USERNAME=lotus8777
ADMIN_EMAIL=lotus8777@gmail.com
ADMIN_PASSWORD=${ADMIN_PASSWORD}
SITE_TITLE=1x2y ID
SITE_SUBTITLE=Unified Identity & SSO Hub
EOF
  chmod 600 "${APP_DIR}/.env"
  echo "Generated ${APP_DIR}/.env"
fi

if [[ -f "${APP_DIR}/src/OrbitalAuth.Web/OrbitalAuth.Web.csproj" ]] && command -v dotnet >/dev/null 2>&1; then
  dotnet publish "${APP_DIR}/src/OrbitalAuth.Web/OrbitalAuth.Web.csproj" -c Release -o "${PUBLISH_DIR}"
fi

cat > "/etc/systemd/system/${SERVICE_NAME}.service" <<EOF
[Unit]
Description=Orbital Auth Unified SSO Service (ASP.NET Core Blazor)
After=network-online.target
Wants=network-online.target

[Service]
Type=simple
WorkingDirectory=${PUBLISH_DIR}
EnvironmentFile=${APP_DIR}/.env
Environment=ASPNETCORE_ENVIRONMENT=Production
ExecStart=/usr/bin/dotnet ${PUBLISH_DIR}/OrbitalAuth.Web.dll
Restart=always
RestartSec=3
StandardOutput=journal
StandardError=journal

[Install]
WantedBy=multi-user.target
EOF

systemctl daemon-reload
systemctl enable --now "${SERVICE_NAME}"
systemctl status --no-pager "${SERVICE_NAME}" | head -n 12
