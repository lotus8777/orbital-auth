import React, { useCallback, useEffect, useState } from 'react';
import {
  Activity,
  Check,
  Copy,
  KeyRound,
  Languages,
  LogOut,
  Moon,
  Plus,
  Shield,
  Sun,
  Ticket,
  Trash2,
  UserPlus,
  Users,
} from 'lucide-react';
import { AdminOverview, AuthConfig, AuthUser, RegistrationMode } from './types';

function parseHashRoute(): { view: 'hub' | 'login' | 'register' | 'authorize' | 'admin'; params: URLSearchParams } {
  const raw = window.location.hash || '#/';
  const [pathPart, queryPart] = raw.replace(/^#/, '').split('?');
  const params = new URLSearchParams(queryPart || '');
  if (pathPart === '/login') return { view: 'login', params };
  if (pathPart === '/register') return { view: 'register', params };
  if (pathPart === '/authorize') return { view: 'authorize', params };
  if (pathPart === '/admin') return { view: 'admin', params };
  return { view: 'hub', params };
}

export function App() {
  const [dark, setDark] = useState<boolean>(() => localStorage.getItem('orbital_auth_theme') !== 'light');
  const [lang, setLang] = useState<'zh' | 'en'>(() => (localStorage.getItem('orbital_auth_lang') === 'en' ? 'en' : 'zh'));
  const [route, setRoute] = useState(parseHashRoute);
  const [config, setConfig] = useState<AuthConfig>({
    site_title: '1x2y ID',
    site_subtitle: 'Unified Identity & SSO Hub',
    registration_mode: 'invite',
  });
  const [user, setUser] = useState<AuthUser | null>(null);
  const [loading, setLoading] = useState(true);
  const [notice, setNotice] = useState('');
  const [err, setErr] = useState('');

  // Login / Register state
  const [loginId, setLoginId] = useState('');
  const [password, setPassword] = useState('');
  const [regUser, setRegUser] = useState('');
  const [regEmail, setRegEmail] = useState('');
  const [regDisplay, setRegDisplay] = useState('');
  const [regPass, setRegPass] = useState('');
  const [regInvite, setRegInvite] = useState(() => parseHashRoute().params.get('invite') || '');

  // Profile / Password state
  const [profName, setProfName] = useState('');
  const [profEmail, setProfEmail] = useState('');
  const [oldPw, setOldPw] = useState('');
  const [newPw, setNewPw] = useState('');

  // Admin state
  const [overview, setOverview] = useState<AdminOverview | null>(null);
  const [inviteNote, setInviteNote] = useState('');
  const [inviteUses, setInviteUses] = useState(1);
  const [inviteHours, setInviteHours] = useState(168);
  const [copiedCode, setCopiedCode] = useState('');
  const [clientName, setClientName] = useState('');
  const [clientRedirect, setClientRedirect] = useState('');

  // OAuth Authorize state
  const [oauthClientName, setOauthClientName] = useState('');

  useEffect(() => {
    document.documentElement.classList.toggle('dark', dark);
    localStorage.setItem('orbital_auth_theme', dark ? 'dark' : 'light');
  }, [dark]);

  useEffect(() => {
    localStorage.setItem('orbital_auth_lang', lang);
  }, [lang]);

  useEffect(() => {
    const onHash = () => {
      const next = parseHashRoute();
      setRoute(next);
      setErr('');
      const inv = next.params.get('invite');
      if (inv) setRegInvite(inv);
    };
    window.addEventListener('hashchange', onHash);
    return () => window.removeEventListener('hashchange', onHash);
  }, []);

  const refreshMe = useCallback(async () => {
    try {
      const [cfgRes, meRes] = await Promise.all([fetch('./api/config'), fetch('./api/me')]);
      if (cfgRes.ok) {
        const c = (await cfgRes.json()) as AuthConfig;
        setConfig(c);
        document.title = `${c.site_title} · ${c.site_subtitle}`;
      }
      if (meRes.ok) {
        const m = await meRes.json();
        setUser(m.user || null);
        if (m.user) {
          setProfName(m.user.display_name || m.user.username);
          setProfEmail(m.user.email || '');
        }
      }
    } finally {
      setLoading(false);
    }
  }, []);

  const refreshAdmin = useCallback(async () => {
    const res = await fetch('./api/admin/overview');
    if (res.ok) {
      setOverview((await res.json()) as AdminOverview);
    }
  }, []);

  useEffect(() => {
    refreshMe();
  }, [refreshMe]);

  useEffect(() => {
    if (route.view === 'admin' && user?.role === 'admin') {
      refreshAdmin();
    }
  }, [route.view, user, refreshAdmin]);

  useEffect(() => {
    if (route.view === 'authorize') {
      const cid = route.params.get('client_id') || '';
      if (cid) {
        fetch(`./api/oauth/client?client_id=${encodeURIComponent(cid)}`)
          .then((r) => (r.ok ? r.json() : null))
          .then((d) => setOauthClientName(d?.name || cid))
          .catch(() => setOauthClientName(cid));
      }
    }
  }, [route]);

  const navigate = (hash: string) => {
    window.location.hash = hash;
  };

  const returnTo = route.params.get('return_to') || '';

  const handleLogin = async (e: React.FormEvent) => {
    e.preventDefault();
    setErr('');
    const res = await fetch('./api/login', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ login: loginId, password, return_to: returnTo }),
    });
    const data = await res.json();
    if (!res.ok) {
      setErr(data.error || 'Login failed');
      return;
    }
    if (data.redirect_url) {
      window.location.href = data.redirect_url;
      return;
    }
    setPassword('');
    await refreshMe();
    navigate('#/');
  };

  const handleRegister = async (e: React.FormEvent) => {
    e.preventDefault();
    setErr('');
    const res = await fetch('./api/register', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        username: regUser,
        email: regEmail,
        display_name: regDisplay,
        password: regPass,
        invite_code: regInvite,
        return_to: returnTo,
      }),
    });
    const data = await res.json();
    if (!res.ok) {
      setErr(data.error || 'Registration failed');
      return;
    }
    if (data.redirect_url) {
      window.location.href = data.redirect_url;
      return;
    }
    await refreshMe();
    navigate('#/');
  };

  const handleLogout = async () => {
    await fetch('./api/logout', { method: 'POST' });
    setUser(null);
    setOverview(null);
    navigate('#/login');
  };

  const handleApproveOAuth = async () => {
    const cid = route.params.get('client_id') || '';
    const ruri = route.params.get('redirect_uri') || '';
    const state = route.params.get('state') || '';
    const scope = route.params.get('scope') || 'openid profile email';
    const res = await fetch('./api/oauth/approve', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ client_id: cid, redirect_uri: ruri, scope }),
    });
    const data = await res.json();
    if (!res.ok) {
      setErr(data.error || 'Authorize failed');
      return;
    }
    const url = new URL(ruri);
    url.searchParams.set('code', data.code);
    if (state) url.searchParams.set('state', state);
    window.location.href = url.toString();
  };

  const showNotice = (msg: string) => {
    setNotice(msg);
    setTimeout(() => setNotice(''), 2500);
  };

  const zh = lang === 'zh';

  return (
    <div className="min-h-screen flex flex-col">
      {/* Header */}
      <header className="border-b border-[var(--border-subtle)] backdrop-blur-xl bg-[var(--bg-canvas)]/80 sticky top-0 z-30">
        <div className="max-w-5xl mx-auto px-4 sm:px-6 h-16 flex items-center justify-between gap-3">
          <button onClick={() => navigate('#/')} className="flex items-center gap-3 text-left cursor-pointer">
            <div className="w-9 h-9 rounded-xl bg-gradient-to-br from-cyan-500/20 to-indigo-500/20 border border-cyan-400/35 flex items-center justify-center">
              <KeyRound className="w-4 h-4 text-cyan-400" />
            </div>
            <div>
              <div className="font-display font-bold text-base text-[var(--text-primary)] leading-none">
                {config.site_title}
              </div>
              <div className="text-[11px] font-mono-num text-[var(--text-muted)] mt-1">
                {config.site_subtitle}
              </div>
            </div>
          </button>

          <div className="flex items-center gap-2">
            <button
              onClick={() => setLang(zh ? 'en' : 'zh')}
              className="inline-flex items-center gap-1 h-9 px-2.5 rounded-lg border border-[var(--border-subtle)] bg-[var(--bg-surface)] text-xs font-mono-num text-[var(--text-secondary)] cursor-pointer"
            >
              <Languages className="w-3.5 h-3.5 text-cyan-400" />
              {zh ? '中文' : 'EN'}
            </button>
            <button
              onClick={() => setDark(!dark)}
              className="inline-flex items-center justify-center w-9 h-9 rounded-lg border border-[var(--border-subtle)] bg-[var(--bg-surface)] text-[var(--text-secondary)] cursor-pointer"
            >
              {dark ? <Moon className="w-4 h-4 text-indigo-400" /> : <Sun className="w-4 h-4 text-amber-500" />}
            </button>
            {user?.role === 'admin' && (
              <button
                onClick={() => navigate(route.view === 'admin' ? '#/' : '#/admin')}
                className="inline-flex items-center gap-1.5 h-9 px-3 rounded-lg border border-[var(--border-subtle)] bg-[var(--bg-surface)] hover:border-cyan-400/50 text-xs font-medium text-[var(--text-primary)] cursor-pointer"
              >
                <Shield className="w-3.5 h-3.5 text-cyan-400" />
                <span>{route.view === 'admin' ? (zh ? '用户中心' : 'Hub') : zh ? '管理后台' : 'Admin'}</span>
              </button>
            )}
            {user && (
              <button
                onClick={handleLogout}
                className="inline-flex items-center gap-1.5 h-9 px-3 rounded-lg border border-[var(--border-subtle)] bg-[var(--bg-surface)] hover:border-rose-400/50 text-xs text-rose-400 cursor-pointer"
              >
                <LogOut className="w-3.5 h-3.5" />
                <span className="hidden sm:inline">{zh ? '退出' : 'Sign Out'}</span>
              </button>
            )}
          </div>
        </div>
      </header>

      <main className="flex-1 w-full max-w-5xl mx-auto px-4 sm:px-6 py-8">
        {notice && (
          <div className="mb-4 px-4 py-2.5 rounded-xl bg-emerald-500/15 border border-emerald-500/30 text-xs text-emerald-300">
            {notice}
          </div>
        )}

        {loading ? (
          <div className="orbital-card rounded-2xl p-8 text-center text-sm text-[var(--text-muted)]">Loading...</div>
        ) : route.view === 'authorize' ? (
          user ? (
            <div className="orbital-card rounded-2xl p-6 max-w-md mx-auto space-y-4">
              <h1 className="font-display font-bold text-lg text-[var(--text-primary)]">
                {zh ? '授权登录确认' : 'Authorize Application'}
              </h1>
              <p className="text-xs text-[var(--text-secondary)]">
                {zh ? `应用「${oauthClientName}」请求访问你的 ${config.site_title} 账号信息（用户名、邮箱、角色）。` : `Application "${oauthClientName}" is requesting access to your ${config.site_title} identity.`}
              </p>
              <div className="p-3 rounded-xl bg-[var(--bg-canvas)]/60 border border-[var(--border-subtle)] text-xs font-mono-num">
                {user.display_name} (@{user.username}) · {user.email}
              </div>
              {err && <div className="text-xs text-rose-400">{err}</div>}
              <div className="flex gap-2">
                <button
                  onClick={handleApproveOAuth}
                  className="flex-1 h-10 rounded-xl bg-cyan-500 hover:bg-cyan-400 text-slate-950 font-semibold text-sm cursor-pointer"
                >
                  {zh ? '同意并继续' : 'Approve & Continue'}
                </button>
                <button
                  onClick={() => navigate('#/')}
                  className="px-4 h-10 rounded-xl border border-[var(--border-subtle)] text-xs text-[var(--text-secondary)] cursor-pointer"
                >
                  {zh ? '取消' : 'Cancel'}
                </button>
              </div>
            </div>
          ) : (
            <div className="orbital-card rounded-2xl p-6 max-w-md mx-auto text-center space-y-3">
              <div className="text-sm text-[var(--text-secondary)]">
                {zh ? '请先登录后再授权应用访问' : 'Please sign in first to authorize this application'}
              </div>
              <button
                onClick={() =>
                  navigate(`#/login?return_to=${encodeURIComponent(window.location.href)}`)
                }
                className="px-5 h-10 rounded-xl bg-cyan-500 text-slate-950 font-semibold text-sm cursor-pointer"
              >
                {zh ? '前往登录' : 'Sign In'}
              </button>
            </div>
          )
        ) : !user || route.view === 'login' || route.view === 'register' ? (
          route.view === 'register' ? (
            <form onSubmit={handleRegister} className="orbital-card rounded-2xl p-6 max-w-md mx-auto space-y-4">
              <div className="flex items-center justify-between">
                <h1 className="font-display font-bold text-lg text-[var(--text-primary)] flex items-center gap-2">
                  <UserPlus className="w-5 h-5 text-cyan-400" />
                  {zh ? '注册 1x2y 统一账号' : 'Create 1x2y Account'}
                </h1>
                <span className="text-[11px] font-mono-num px-2 py-0.5 rounded-full bg-[var(--bg-chip)] border border-[var(--border-subtle)] text-[var(--text-muted)]">
                  {config.registration_mode.toUpperCase()}
                </span>
              </div>

              {config.registration_mode === 'closed' ? (
                <div className="p-4 rounded-xl bg-rose-500/10 border border-rose-500/25 text-xs text-rose-300">
                  {zh ? '当前管理员已关闭新用户注册，请联系管理员开启或提供账号。' : 'Registration is currently closed by administrator.'}
                </div>
              ) : (
                <>
                  <input
                    value={regUser}
                    onChange={(e) => setRegUser(e.target.value)}
                    placeholder={zh ? '用户名（3-24位字母数字下划线）' : 'Username (3-24 chars)'}
                    className="w-full h-10 px-3 rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-canvas)] text-sm"
                    required
                  />
                  <input
                    type="email"
                    value={regEmail}
                    onChange={(e) => setRegEmail(e.target.value)}
                    placeholder={zh ? '电子邮箱' : 'Email address'}
                    className="w-full h-10 px-3 rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-canvas)] text-sm"
                    required
                  />
                  <input
                    value={regDisplay}
                    onChange={(e) => setRegDisplay(e.target.value)}
                    placeholder={zh ? '显示昵称（可选）' : 'Display name (optional)'}
                    className="w-full h-10 px-3 rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-canvas)] text-sm"
                  />
                  <input
                    type="password"
                    value={regPass}
                    onChange={(e) => setRegPass(e.target.value)}
                    placeholder={zh ? '设置密码（至少 6 位）' : 'Password (min 6 chars)'}
                    className="w-full h-10 px-3 rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-canvas)] text-sm"
                    required
                  />
                  {config.registration_mode === 'invite' && (
                    <input
                      value={regInvite}
                      onChange={(e) => setRegInvite(e.target.value)}
                      placeholder={zh ? '邀请码（必填）' : 'Invite code (required)'}
                      className="w-full h-10 px-3 rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-canvas)] font-mono-num text-sm"
                      required
                    />
                  )}
                  {err && <div className="text-xs text-rose-400">{err}</div>}
                  <button
                    type="submit"
                    className="w-full h-10 rounded-xl bg-cyan-500 hover:bg-cyan-400 text-slate-950 font-semibold text-sm cursor-pointer"
                  >
                    {zh ? '完成注册并登录' : 'Register & Sign In'}
                  </button>
                </>
              )}

              <div className="text-center text-xs text-[var(--text-muted)]">
                {zh ? '已有账号？' : 'Already have an account?'}{' '}
                <button
                  type="button"
                  onClick={() => navigate(returnTo ? `#/login?return_to=${encodeURIComponent(returnTo)}` : '#/login')}
                  className="text-cyan-400 hover:underline cursor-pointer"
                >
                  {zh ? '立即登录' : 'Sign In'}
                </button>
              </div>
            </form>
          ) : (
            <form onSubmit={handleLogin} className="orbital-card rounded-2xl p-6 max-w-md mx-auto space-y-4">
              <div>
                <h1 className="font-display font-bold text-lg text-[var(--text-primary)]">
                  {zh ? '登录 1x2y 统一账号' : 'Sign in to 1x2y ID'}
                </h1>
                <p className="text-xs text-[var(--text-muted)] mt-1">
                  {zh ? '一次登录，畅通 pulse.1x2y.uk 及全部子域站点' : 'Single sign-on across all 1x2y.uk services'}
                </p>
              </div>
              <input
                value={loginId}
                onChange={(e) => setLoginId(e.target.value)}
                placeholder={zh ? '用户名或邮箱' : 'Username or email'}
                className="w-full h-10 px-3 rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-canvas)] text-sm"
                autoFocus
                required
              />
              <input
                type="password"
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                placeholder={zh ? '密码' : 'Password'}
                className="w-full h-10 px-3 rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-canvas)] text-sm"
                required
              />
              {err && <div className="text-xs text-rose-400">{err}</div>}
              <button
                type="submit"
                className="w-full h-10 rounded-xl bg-cyan-500 hover:bg-cyan-400 text-slate-950 font-semibold text-sm cursor-pointer"
              >
                {zh ? '登录' : 'Sign In'}
              </button>
              {config.registration_mode !== 'closed' && (
                <div className="text-center text-xs text-[var(--text-muted)]">
                  {zh ? '还没有账号？' : "Don't have an account?"}{' '}
                  <button
                    type="button"
                    onClick={() => navigate(returnTo ? `#/register?return_to=${encodeURIComponent(returnTo)}` : '#/register')}
                    className="text-cyan-400 hover:underline cursor-pointer"
                  >
                    {zh ? '注册新账号' : 'Register'}
                  </button>
                </div>
              )}
            </form>
          )
        ) : route.view === 'admin' && user.role === 'admin' && overview ? (
          <div className="space-y-6">
            {/* Registration Mode & Site Config */}
            <div className="orbital-card rounded-2xl p-5 space-y-4">
              <h2 className="font-display font-semibold text-sm flex items-center gap-2">
                <Shield className="w-4 h-4 text-cyan-400" />
                {zh ? '注册策略与全局配置' : 'Registration Policy & Settings'}
              </h2>
              <div className="grid grid-cols-1 sm:grid-cols-3 gap-2.5 text-xs">
                {(
                  [
                    ['open', zh ? '开放注册' : 'Open', zh ? '任何人可直接注册' : 'Anyone can register'],
                    ['invite', zh ? '邀请码注册' : 'Invite Only', zh ? '凭有效邀请码注册（推荐）' : 'Requires invite code'],
                    ['closed', zh ? '关闭注册' : 'Closed', zh ? '禁止外部注册新账号' : 'Block new signups'],
                  ] as [RegistrationMode, string, string][]
                ).map(([mode, title, desc]) => (
                  <button
                    key={mode}
                    onClick={async () => {
                      const res = await fetch('./api/admin/settings', {
                        method: 'PUT',
                        headers: { 'Content-Type': 'application/json' },
                        body: JSON.stringify({ registration_mode: mode }),
                      });
                      if (res.ok) {
                        const cfg = (await res.json()) as AuthConfig;
                        setConfig(cfg);
                        refreshAdmin();
                        showNotice(`${zh ? '已切换为' : 'Mode:'} ${title}`);
                      }
                    }}
                    className={`p-3 rounded-xl border text-left cursor-pointer transition-colors ${
                      overview.config.registration_mode === mode
                        ? 'bg-cyan-500/15 border-cyan-400/50 text-cyan-300'
                        : 'bg-[var(--bg-canvas)]/55 border-[var(--border-subtle)] text-[var(--text-secondary)]'
                    }`}
                  >
                    <div className="font-semibold">{title}</div>
                    <div className="text-[11px] opacity-75 mt-0.5">{desc}</div>
                  </button>
                ))}
              </div>
            </div>

            {/* Invite Codes */}
            <div className="orbital-card rounded-2xl p-5 space-y-4">
              <h2 className="font-display font-semibold text-sm flex items-center gap-2">
                <Ticket className="w-4 h-4 text-emerald-400" />
                {zh ? '邀请码管理' : 'Invite Codes'}
              </h2>
              <div className="flex flex-wrap gap-2 text-xs">
                <input
                  value={inviteNote}
                  onChange={(e) => setInviteNote(e.target.value)}
                  placeholder={zh ? '备注（如：发给朋友）' : 'Note'}
                  className="h-9 px-3 rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-canvas)] flex-1 min-w-[160px]"
                />
                <input
                  type="number"
                  min={1}
                  value={inviteUses}
                  onChange={(e) => setInviteUses(Number(e.target.value) || 1)}
                  title={zh ? '可用次数' : 'Max uses'}
                  className="h-9 px-3 rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-canvas)] w-24 font-mono-num"
                />
                <input
                  type="number"
                  min={0}
                  value={inviteHours}
                  onChange={(e) => setInviteHours(Number(e.target.value) || 0)}
                  title={zh ? '有效小时（0=永不过期）' : 'Expires hours'}
                  className="h-9 px-3 rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-canvas)] w-28 font-mono-num"
                />
                <button
                  onClick={async () => {
                    const res = await fetch('./api/admin/invites', {
                      method: 'POST',
                      headers: { 'Content-Type': 'application/json' },
                      body: JSON.stringify({ note: inviteNote, max_uses: inviteUses, expires_hours: inviteHours }),
                    });
                    if (res.ok) {
                      setInviteNote('');
                      refreshAdmin();
                      showNotice(zh ? '邀请码已生成' : 'Invite created');
                    }
                  }}
                  className="inline-flex items-center gap-1 px-4 h-9 rounded-xl bg-cyan-500 text-slate-950 font-semibold cursor-pointer"
                >
                  <Plus className="w-3.5 h-3.5" />
                  {zh ? '生成邀请码' : 'Create'}
                </button>
              </div>
              <div className="space-y-2 text-xs font-mono-num">
                {overview.invites.map((inv) => {
                  const link = `${window.location.origin}/#/register?invite=${inv.code}`;
                  return (
                    <div
                      key={inv.code}
                      className="flex flex-wrap items-center justify-between gap-2 p-2.5 rounded-xl bg-[var(--bg-canvas)]/55 border border-[var(--border-subtle)]"
                    >
                      <div className="flex items-center gap-3">
                        <span className="text-cyan-300 font-semibold">{inv.code}</span>
                        <span className="text-[var(--text-muted)]">
                          {inv.uses}/{inv.max_uses || '∞'}
                        </span>
                        {inv.note && <span className="text-[var(--text-secondary)]">{inv.note}</span>}
                      </div>
                      <div className="flex items-center gap-1.5">
                        <button
                          onClick={() => {
                            navigator.clipboard.writeText(link);
                            setCopiedCode(inv.code);
                            setTimeout(() => setCopiedCode(''), 1800);
                          }}
                          className="inline-flex items-center gap-1 px-2.5 h-7 rounded-lg bg-[var(--bg-chip)] border border-[var(--border-subtle)] text-[var(--text-secondary)] cursor-pointer"
                        >
                          {copiedCode === inv.code ? <Check className="w-3 h-3 text-emerald-400" /> : <Copy className="w-3 h-3" />}
                          {zh ? '复制链接' : 'Copy URL'}
                        </button>
                        <button
                          onClick={async () => {
                            await fetch(`./api/admin/invites?code=${encodeURIComponent(inv.code)}`, { method: 'DELETE' });
                            refreshAdmin();
                          }}
                          className="px-2 h-7 rounded-lg bg-rose-500/15 text-rose-400 border border-rose-500/25 cursor-pointer"
                        >
                          <Trash2 className="w-3 h-3" />
                        </button>
                      </div>
                    </div>
                  );
                })}
              </div>
            </div>

            {/* Users */}
            <div className="orbital-card rounded-2xl p-5 space-y-3">
              <h2 className="font-display font-semibold text-sm flex items-center gap-2">
                <Users className="w-4 h-4 text-indigo-400" />
                {zh ? '用户列表' : 'Users'} ({overview.users.length})
              </h2>
              <div className="space-y-2 text-xs">
                {overview.users.map((u) => (
                  <div
                    key={u.id}
                    className="flex flex-wrap items-center justify-between gap-2 p-2.5 rounded-xl bg-[var(--bg-canvas)]/55 border border-[var(--border-subtle)]"
                  >
                    <div className="font-mono-num">
                      <span className="font-semibold text-[var(--text-primary)]">{u.username}</span>
                      <span className="text-[var(--text-muted)] ml-2">{u.email}</span>
                    </div>
                    <div className="flex items-center gap-2">
                      <select
                        value={u.role}
                        onChange={async (e) => {
                          await fetch('./api/admin/user', {
                            method: 'PUT',
                            headers: { 'Content-Type': 'application/json' },
                            body: JSON.stringify({ id: u.id, role: e.target.value, status: u.status }),
                          });
                          refreshAdmin();
                        }}
                        className="h-7 px-2 rounded-lg border border-[var(--border-subtle)] bg-[var(--bg-surface)] font-mono-num"
                      >
                        <option value="user">user</option>
                        <option value="admin">admin</option>
                      </select>
                      <select
                        value={u.status}
                        onChange={async (e) => {
                          await fetch('./api/admin/user', {
                            method: 'PUT',
                            headers: { 'Content-Type': 'application/json' },
                            body: JSON.stringify({ id: u.id, role: u.role, status: e.target.value }),
                          });
                          refreshAdmin();
                        }}
                        className="h-7 px-2 rounded-lg border border-[var(--border-subtle)] bg-[var(--bg-surface)] font-mono-num"
                      >
                        <option value="active">active</option>
                        <option value="disabled">disabled</option>
                      </select>
                      {u.username !== user.username && (
                        <button
                          onClick={async () => {
                            await fetch(`./api/admin/user?id=${u.id}`, { method: 'DELETE' });
                            refreshAdmin();
                          }}
                          className="px-2 h-7 rounded-lg bg-rose-500/15 text-rose-400 border border-rose-500/25 cursor-pointer"
                        >
                          <Trash2 className="w-3 h-3" />
                        </button>
                      )}
                    </div>
                  </div>
                ))}
              </div>
            </div>

            {/* OAuth Clients */}
            <div className="orbital-card rounded-2xl p-5 space-y-3">
              <h2 className="font-display font-semibold text-sm">
                {zh ? 'OAuth2 / OIDC 接入应用' : 'OAuth2 / OIDC Clients'}
              </h2>
              <div className="flex flex-wrap gap-2 text-xs">
                <input
                  value={clientName}
                  onChange={(e) => setClientName(e.target.value)}
                  placeholder={zh ? '应用名称' : 'App name'}
                  className="h-9 px-3 rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-canvas)]"
                />
                <input
                  value={clientRedirect}
                  onChange={(e) => setClientRedirect(e.target.value)}
                  placeholder={zh ? '回调 URL (https://...)' : 'Redirect URI'}
                  className="h-9 px-3 rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-canvas)] flex-1 min-w-[200px]"
                />
                <button
                  onClick={async () => {
                    const res = await fetch('./api/admin/clients', {
                      method: 'POST',
                      headers: { 'Content-Type': 'application/json' },
                      body: JSON.stringify({ name: clientName, redirect_uris: clientRedirect }),
                    });
                    if (res.ok) {
                      setClientName('');
                      setClientRedirect('');
                      refreshAdmin();
                    }
                  }}
                  className="px-4 h-9 rounded-xl bg-cyan-500 text-slate-950 font-semibold cursor-pointer"
                >
                  {zh ? '添加应用' : 'Add Client'}
                </button>
              </div>
              <div className="space-y-2 text-xs font-mono-num">
                {overview.clients.map((c) => (
                  <div
                    key={c.client_id}
                    className="p-2.5 rounded-xl bg-[var(--bg-canvas)]/55 border border-[var(--border-subtle)] flex flex-wrap justify-between gap-2"
                  >
                    <div>
                      <span className="font-semibold text-[var(--text-primary)]">{c.name}</span>
                      <span className="text-cyan-300 ml-2">{c.client_id}</span>
                      <span className="text-[var(--text-muted)] ml-2">{c.redirect_uris}</span>
                    </div>
                    <span className="text-[11px] text-[var(--text-muted)]">secret: {c.client_secret}</span>
                  </div>
                ))}
              </div>
            </div>
          </div>
        ) : (
          /* User Hub & Connected Apps */
          <div className="space-y-6">
            <div className="orbital-card rounded-2xl p-6 flex flex-wrap items-center justify-between gap-4">
              <div>
                <div className="text-xs font-mono-num text-emerald-400 uppercase tracking-wider">
                  ACTIVE SSO SESSION · .1X2Y.UK
                </div>
                <h1 className="font-display font-bold text-2xl text-[var(--text-primary)] mt-1">
                  {user.display_name} <span className="text-base font-mono-num text-[var(--text-muted)]">@{user.username}</span>
                </h1>
                <div className="text-xs font-mono-num text-[var(--text-muted)] mt-1">
                  {user.email} · {user.role.toUpperCase()}
                </div>
              </div>
              <div className="flex flex-wrap gap-2">
                <a
                  href="https://pulse.1x2y.uk/"
                  className="inline-flex items-center gap-2 px-4 h-10 rounded-xl bg-cyan-500 hover:bg-cyan-400 text-slate-950 font-semibold text-xs"
                >
                  <Activity className="w-4 h-4" />
                  {zh ? '进入 VPS Pulse 探针面板' : 'Open VPS Pulse'}
                </a>
                <a
                  href="https://pulse.1x2y.uk/#/join"
                  className="inline-flex items-center gap-2 px-4 h-10 rounded-xl border border-[var(--border-strong)] bg-[var(--bg-canvas)]/70 text-xs font-medium text-[var(--text-primary)]"
                >
                  {zh ? '挂载我的 VPS 探针' : 'Connect My VPS'}
                </a>
              </div>
            </div>

            <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
              <form
                onSubmit={async (e) => {
                  e.preventDefault();
                  const res = await fetch('./api/me/profile', {
                    method: 'PUT',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ display_name: profName, email: profEmail }),
                  });
                  if (res.ok) {
                    await refreshMe();
                    showNotice(zh ? '个人资料已更新' : 'Profile updated');
                  }
                }}
                className="orbital-card rounded-2xl p-5 space-y-3 text-xs"
              >
                <h2 className="font-display font-semibold text-sm text-[var(--text-primary)]">
                  {zh ? '个人资料' : 'Profile'}
                </h2>
                <input
                  value={profName}
                  onChange={(e) => setProfName(e.target.value)}
                  placeholder={zh ? '显示昵称' : 'Display Name'}
                  className="w-full h-9 px-3 rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-canvas)]"
                />
                <input
                  type="email"
                  value={profEmail}
                  onChange={(e) => setProfEmail(e.target.value)}
                  placeholder={zh ? '电子邮箱' : 'Email'}
                  className="w-full h-9 px-3 rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-canvas)]"
                />
                <button
                  type="submit"
                  className="px-4 h-9 rounded-xl bg-cyan-500 text-slate-950 font-semibold cursor-pointer"
                >
                  {zh ? '保存资料' : 'Save Profile'}
                </button>
              </form>

              <form
                onSubmit={async (e) => {
                  e.preventDefault();
                  setErr('');
                  const res = await fetch('./api/me/password', {
                    method: 'PUT',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ old_password: oldPw, new_password: newPw }),
                  });
                  const d = await res.json();
                  if (!res.ok) {
                    setErr(d.error || 'Failed');
                    return;
                  }
                  setOldPw('');
                  setNewPw('');
                  showNotice(zh ? '密码已修改' : 'Password updated');
                }}
                className="orbital-card rounded-2xl p-5 space-y-3 text-xs"
              >
                <h2 className="font-display font-semibold text-sm text-[var(--text-primary)]">
                  {zh ? '修改密码' : 'Change Password'}
                </h2>
                <input
                  type="password"
                  value={oldPw}
                  onChange={(e) => setOldPw(e.target.value)}
                  placeholder={zh ? '当前密码' : 'Current password'}
                  className="w-full h-9 px-3 rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-canvas)]"
                  required
                />
                <input
                  type="password"
                  value={newPw}
                  onChange={(e) => setNewPw(e.target.value)}
                  placeholder={zh ? '新密码（至少 6 位）' : 'New password'}
                  className="w-full h-9 px-3 rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-canvas)]"
                  required
                />
                {err && <div className="text-rose-400">{err}</div>}
                <button
                  type="submit"
                  className="px-4 h-9 rounded-xl bg-indigo-500 text-white font-semibold cursor-pointer"
                >
                  {zh ? '更新密码' : 'Update Password'}
                </button>
              </form>
            </div>
          </div>
        )}
      </main>
    </div>
  );
}

export default App;
