# 1x2y ID · Orbital Auth SSO

轻量级统一身份认证与单点登录（SSO）中心，纯 Python 3 标准库后端 + SQLite WAL + React/Vite/Tailwind 前端。

## 核心特性

- **一次注册，多站通用**：
  - **同主域无缝互通**：通过 `Domain=.1x2y.uk` 安全 `HttpOnly` Cookie，在 `auth.1x2y.uk` 登录后访问 `pulse.1x2y.uk` 及所有子域名站点直接免密登录。
  - **标准 OAuth2 / OIDC 协议**：提供 `/.well-known/openid-configuration`、`/oauth/token`（签发 HS256 `id_token`）、`/oauth/userinfo` 与授权确认页 `#/authorize`，支持跨域名第三方站点接入。
- **灵活注册控制**：管理员后台一键切换三种模式：
  - `open`：开放注册
  - `invite`：邀请码注册（默认，支持生成带有效次数/过期时间的一键邀请链接）
  - `closed`：关闭注册
- **零第三方后端依赖**：仅依赖 Python 3.10–3.14 标准库，单进程低内存运行（~25 MB）。
- **安全设计**：`scrypt` 随机加盐哈希密码、会话 Token 仅存储 SHA-256 摘要、`return_to` 白名单防开放重定向、完整管理审计日志。

## 环境变量

| 变量 | 默认值 | 说明 |
| :--- | :--- | :--- |
| `HOST` | `127.0.0.1` | 监听地址 |
| `PORT` | `3090` | 监听端口 |
| `DATA_DIR` | `./data` | SQLite 数据目录 |
| `COOKIE_DOMAIN` | `.1x2y.uk` | 跨子域共享 Cookie 域（本地测试留空） |
| `ISSUER` | `https://auth.1x2y.uk` | OIDC Issuer URL |
| `JWT_SECRET` | 随机生成 | OIDC ID Token 签名密钥 |
| `ADMIN_USERNAME` | `lotus8777` | 初始管理员用户名 |
| `ADMIN_EMAIL` | `lotus8777@gmail.com` | 初始管理员邮箱 |
| `ADMIN_PASSWORD` | 随机生成 | 初始管理员密码 |
