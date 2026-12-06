import React, { useCallback, useEffect, useState } from 'react';
import { BsModal } from './components/BsModal';
import { AdminOverview, AuthConfig, AuthUser, OAuthClient, RegistrationMode } from './types';

type RouteView = 'hub' | 'login' | 'register' | 'reset' | 'authorize' | 'admin';
type AdminTab = 'settings' | 'users' | 'invites' | 'clients' | 'logs';
type ActiveModal =
  | null
  | { type: 'editProfile' }
  | { type: 'changePassword' }
  | { type: 'editSettings' }
  | { type: 'testEmail' }
  | { type: 'editUser'; target: AuthUser }
  | { type: 'createInvite' }
  | { type: 'createClient' }
  | {
      type: 'confirmDelete';
      kind: 'user' | 'invite' | 'client';
      id: string;
      label: string;
    };

function parseHashRoute(): { view: RouteView; params: URLSearchParams } {
  const raw = window.location.hash || '#/';
  const [pathPart, queryPart] = raw.replace(/^#/, '').split('?');
  const params = new URLSearchParams(queryPart || '');
  if (pathPart === '/login') return { view: 'login', params };
  if (pathPart === '/register') return { view: 'register', params };
  if (pathPart === '/reset') return { view: 'reset', params };
  if (pathPart === '/authorize') return { view: 'authorize', params };
  if (pathPart === '/admin') return { view: 'admin', params };
  return { view: 'hub', params };
}

function parseAdminTab(params: URLSearchParams): AdminTab | null {
  const t = params.get('tab');
  if (t === 'settings' || t === 'users' || t === 'invites' || t === 'clients' || t === 'logs') {
    return t;
  }
  return null;
}

function formatTs(ts: number, emptyLabel = '-'): string {
  if (!ts || ts <= 0) return emptyLabel;
  return new Date(ts * 1000).toLocaleString();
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
  const [loginCaptcha, setLoginCaptcha] = useState('');
  const [captchaNonce, setCaptchaNonce] = useState<number>(() => Date.now());
  const [regUser, setRegUser] = useState('');
  const [regEmail, setRegEmail] = useState('');
  const [regDisplay, setRegDisplay] = useState('');
  const [regPass, setRegPass] = useState('');
  const [regInvite, setRegInvite] = useState(() => parseHashRoute().params.get('invite') || '');
  const [regCode, setRegCode] = useState('');
  const [regCooldown, setRegCooldown] = useState(0);
  const [sendingCode, setSendingCode] = useState(false);

  // Reset password state
  const [resetEmail, setResetEmail] = useState('');
  const [resetCode, setResetCode] = useState('');
  const [resetNewPass, setResetNewPass] = useState('');
  const [resetCooldown, setResetCooldown] = useState(0);

  // Admin state
  const [adminTab, setAdminTab] = useState<AdminTab>(() => parseAdminTab(parseHashRoute().params) || 'settings');
  const [overview, setOverview] = useState<AdminOverview | null>(null);
  const [copiedKey, setCopiedKey] = useState('');

  // Modal state & form buffers
  const [modal, setModal] = useState<ActiveModal>(null);
  const [modalErr, setModalErr] = useState('');
  const [modalBusy, setModalBusy] = useState(false);

  const [profName, setProfName] = useState('');
  const [profEmail, setProfEmail] = useState('');
  const [oldPw, setOldPw] = useState('');
  const [newPw, setNewPw] = useState('');

  const [setSiteTitle, setSetSiteTitle] = useState('');
  const [setSiteSubtitle, setSetSiteSubtitle] = useState('');
  const [setRegMode, setSetRegMode] = useState<RegistrationMode>('invite');
  const [setReqEmailVerify, setSetReqEmailVerify] = useState(true);

  const [testEmailTo, setTestEmailTo] = useState('');
  const [editUserRole, setEditUserRole] = useState<'admin' | 'user'>('user');
  const [editUserStatus, setEditUserStatus] = useState<'active' | 'disabled'>('active');

  const [inviteNote, setInviteNote] = useState('');
  const [inviteUses, setInviteUses] = useState(1);
  const [inviteHours, setInviteHours] = useState(168);

  const [clientName, setClientName] = useState('');
  const [clientRedirect, setClientRedirect] = useState('');

  // OAuth Authorize state
  const [oauthClientName, setOauthClientName] = useState('');

  const zh = lang === 'zh';

  const showNotice = useCallback((msg: string) => {
    setNotice(msg);
    window.setTimeout(() => setNotice(''), 4500);
  }, []);

  const copyText = (key: string, value: string) => {
    navigator.clipboard.writeText(value);
    setCopiedKey(key);
    window.setTimeout(() => setCopiedKey(''), 1800);
  };

  useEffect(() => {
    document.documentElement.setAttribute('data-bs-theme', dark ? 'dark' : 'light');
    localStorage.setItem('orbital_auth_theme', dark ? 'dark' : 'light');
  }, [dark]);

  useEffect(() => {
    localStorage.setItem('orbital_auth_lang', lang);
  }, [lang]);

  useEffect(() => {
    if (regCooldown <= 0 && resetCooldown <= 0) return;
    const timer = window.setInterval(() => {
      setRegCooldown((prev) => (prev > 0 ? prev - 1 : 0));
      setResetCooldown((prev) => (prev > 0 ? prev - 1 : 0));
    }, 1000);
    return () => window.clearInterval(timer);
  }, [regCooldown, resetCooldown]);

  useEffect(() => {
    const onHash = () => {
      const next = parseHashRoute();
      setRoute(next);
      setErr('');
      const inv = next.params.get('invite');
      if (inv) setRegInvite(inv);
      if (next.view === 'login') {
        setLoginCaptcha('');
        setCaptchaNonce(Date.now());
      }
      if (next.view === 'admin') {
        const t = parseAdminTab(next.params);
        if (t) setAdminTab(t);
      }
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

  const closeModal = useCallback(() => {
    setModal(null);
    setModalErr('');
    setModalBusy(false);
  }, []);

  const returnTo = route.params.get('return_to') || '';

  useEffect(() => {
    if (loading || !user || !returnTo) return;
    if (route.view !== 'login' && route.view !== 'register') return;
    try {
      let target = returnTo.trim();
      if (target === 'https://3x4y.us.ci' || target.startsWith('https://3x4y.us.ci/')) {
        target = 'https://sub.1x2y.uk' + (target.slice('https://3x4y.us.ci'.length) || '/');
      }
      const parsed = new URL(target);
      if (
        parsed.protocol === 'https:' &&
        (parsed.hostname === '1x2y.uk' || parsed.hostname.endsWith('.1x2y.uk'))
      ) {
        window.location.href = parsed.toString();
      }
    } catch {
      // ignore invalid return_to URL
    }
  }, [loading, user, route.view, returnTo]);

  const handleLogin = async (e: React.FormEvent) => {
    e.preventDefault();
    setErr('');
    const res = await fetch('./api/login', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        login: loginId,
        password,
        captcha: loginCaptcha,
        return_to: returnTo,
      }),
    });
    const data = await res.json();
    if (!res.ok) {
      setErr(data.error || (zh ? '登录失败' : 'Login failed'));
      setLoginCaptcha('');
      setCaptchaNonce(Date.now());
      return;
    }
    if (data.redirect_url) {
      window.location.href = data.redirect_url;
      return;
    }
    setPassword('');
    setLoginCaptcha('');
    await refreshMe();
    navigate('#/');
  };

  const sendVerifyCode = async (emailAddr: string, purpose: 'register' | 'reset') => {
    setErr('');
    if (!emailAddr.trim()) {
      setErr(zh ? '请先输入电子邮箱' : 'Please enter your email address first');
      return;
    }
    setSendingCode(true);
    try {
      const res = await fetch('./api/email/send-code', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ email: emailAddr.trim(), purpose }),
      });
      const data = await res.json();
      if (!res.ok) {
        setErr(data.error || (zh ? '验证码发送失败' : 'Failed to send verification code'));
        return;
      }
      if (purpose === 'register') {
        setRegCooldown(60);
      } else {
        setResetCooldown(60);
      }
      showNotice(zh ? '6 位验证码已发送至邮箱，10 分钟内有效' : '6-digit code sent to your email (valid for 10m)');
    } finally {
      setSendingCode(false);
    }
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
        email_code: regCode,
        return_to: returnTo,
      }),
    });
    const data = await res.json();
    if (!res.ok) {
      setErr(data.error || (zh ? '注册失败' : 'Registration failed'));
      return;
    }
    if (data.redirect_url) {
      window.location.href = data.redirect_url;
      return;
    }
    setRegCode('');
    await refreshMe();
    navigate('#/');
  };

  const handleResetPassword = async (e: React.FormEvent) => {
    e.preventDefault();
    setErr('');
    const res = await fetch('./api/password/reset', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        email: resetEmail,
        code: resetCode,
        new_password: resetNewPass,
      }),
    });
    const data = await res.json();
    if (!res.ok) {
      setErr(data.error || (zh ? '密码重置失败' : 'Failed to reset password'));
      return;
    }
    setResetCode('');
    setResetNewPass('');
    showNotice(zh ? `账号 ${data.username || ''} 密码已重置，请重新登录` : 'Password reset successful. Please sign in.');
    navigate('#/login');
  };

  const handleLogout = async () => {
    await fetch('./api/logout', { method: 'POST' });
    setUser(null);
    setOverview(null);
    closeModal();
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
      setErr(data.error || (zh ? '授权失败' : 'Authorize failed'));
      return;
    }
    const url = new URL(ruri);
    url.searchParams.set('code', data.code);
    if (state) url.searchParams.set('state', state);
    window.location.href = url.toString();
  };

  // Modal openers
  const openEditProfileModal = () => {
    if (!user) return;
    setProfName(user.display_name || user.username);
    setProfEmail(user.email || '');
    setModalErr('');
    setModal({ type: 'editProfile' });
  };

  const openChangePasswordModal = () => {
    setOldPw('');
    setNewPw('');
    setModalErr('');
    setModal({ type: 'changePassword' });
  };

  const openEditSettingsModal = () => {
    if (!overview) return;
    setSetSiteTitle(overview.config.site_title);
    setSetSiteSubtitle(overview.config.site_subtitle);
    setSetRegMode(overview.config.registration_mode);
    setSetReqEmailVerify(Boolean(overview.config.require_email_verify));
    setModalErr('');
    setModal({ type: 'editSettings' });
  };

  const openTestEmailModal = () => {
    setTestEmailTo(user?.email || 'hi@1x2y.uk');
    setModalErr('');
    setModal({ type: 'testEmail' });
  };

  const openEditUserModal = (target: AuthUser) => {
    setEditUserRole(target.role);
    setEditUserStatus(target.status);
    setModalErr('');
    setModal({ type: 'editUser', target });
  };

  const openCreateInviteModal = () => {
    setInviteNote('');
    setInviteUses(1);
    setInviteHours(168);
    setModalErr('');
    setModal({ type: 'createInvite' });
  };

  const openCreateClientModal = () => {
    setClientName('');
    setClientRedirect('');
    setModalErr('');
    setModal({ type: 'createClient' });
  };

  // Modal submit handlers
  const submitEditProfile = async (e: React.FormEvent) => {
    e.preventDefault();
    setModalErr('');
    setModalBusy(true);
    try {
      const res = await fetch('./api/me/profile', {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ display_name: profName, email: profEmail }),
      });
      const data = await res.json();
      if (!res.ok) {
        setModalErr(data.error || (zh ? '保存资料失败' : 'Failed to update profile'));
        return;
      }
      await refreshMe();
      closeModal();
      showNotice(zh ? '个人资料已更新' : 'Profile updated');
    } finally {
      setModalBusy(false);
    }
  };

  const submitChangePassword = async (e: React.FormEvent) => {
    e.preventDefault();
    setModalErr('');
    setModalBusy(true);
    try {
      const res = await fetch('./api/me/password', {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ old_password: oldPw, new_password: newPw }),
      });
      const data = await res.json();
      if (!res.ok) {
        setModalErr(data.error || (zh ? '修改密码失败' : 'Failed to update password'));
        return;
      }
      closeModal();
      showNotice(zh ? '密码已修改' : 'Password updated');
    } finally {
      setModalBusy(false);
    }
  };

  const submitEditSettings = async (e: React.FormEvent) => {
    e.preventDefault();
    setModalErr('');
    setModalBusy(true);
    try {
      const res = await fetch('./api/admin/settings', {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          site_title: setSiteTitle,
          site_subtitle: setSiteSubtitle,
          registration_mode: setRegMode,
          require_email_verify: setReqEmailVerify,
        }),
      });
      const data = await res.json();
      if (!res.ok) {
        setModalErr(data.error || (zh ? '保存设置失败' : 'Failed to save settings'));
        return;
      }
      const cfg = data as AuthConfig;
      setConfig(cfg);
      document.title = `${cfg.site_title} · ${cfg.site_subtitle}`;
      await refreshAdmin();
      closeModal();
      showNotice(zh ? '全局配置已保存' : 'Settings updated');
    } finally {
      setModalBusy(false);
    }
  };

  const submitTestEmail = async (e: React.FormEvent) => {
    e.preventDefault();
    setModalErr('');
    setModalBusy(true);
    try {
      const res = await fetch('./api/admin/test-email', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ to_email: testEmailTo.trim() }),
      });
      const data = await res.json();
      if (!res.ok) {
        setModalErr(data.error || (zh ? '测试邮件发送失败' : 'Failed to send test email'));
        return;
      }
      closeModal();
      showNotice(zh ? `测试邮件已发送至 ${data.to} (ID: ${data.id || '-'})` : `Test email sent to ${data.to} (${data.id || '-'})`);
    } finally {
      setModalBusy(false);
    }
  };

  const submitEditUser = async (e: React.FormEvent) => {
    e.preventDefault();
    if (modal?.type !== 'editUser') return;
    setModalErr('');
    setModalBusy(true);
    try {
      const res = await fetch('./api/admin/user', {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          id: modal.target.id,
          role: editUserRole,
          status: editUserStatus,
        }),
      });
      const data = await res.json();
      if (!res.ok) {
        setModalErr(data.error || (zh ? '更新用户失败' : 'Failed to update user'));
        return;
      }
      await refreshAdmin();
      closeModal();
      showNotice(zh ? `已更新用户 @${modal.target.username}` : `Updated @${modal.target.username}`);
    } finally {
      setModalBusy(false);
    }
  };

  const submitCreateInvite = async (e: React.FormEvent) => {
    e.preventDefault();
    setModalErr('');
    setModalBusy(true);
    try {
      const res = await fetch('./api/admin/invites', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          note: inviteNote,
          max_uses: inviteUses,
          expires_hours: inviteHours,
        }),
      });
      const data = await res.json();
      if (!res.ok) {
        setModalErr(data.error || (zh ? '创建邀请码失败' : 'Failed to create invite'));
        return;
      }
      await refreshAdmin();
      closeModal();
      showNotice(zh ? `已生成邀请码 ${data.code}` : `Invite created: ${data.code}`);
    } finally {
      setModalBusy(false);
    }
  };

  const submitCreateClient = async (e: React.FormEvent) => {
    e.preventDefault();
    setModalErr('');
    setModalBusy(true);
    try {
      const res = await fetch('./api/admin/clients', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ name: clientName, redirect_uris: clientRedirect }),
      });
      const data = await res.json();
      if (!res.ok) {
        setModalErr(data.error || (zh ? '创建应用失败' : 'Failed to create client'));
        return;
      }
      await refreshAdmin();
      closeModal();
      showNotice(zh ? `已创建应用「${data.name}」` : `Created client "${data.name}"`);
    } finally {
      setModalBusy(false);
    }
  };

  const submitConfirmDelete = async () => {
    if (modal?.type !== 'confirmDelete') return;
    setModalErr('');
    setModalBusy(true);
    try {
      let url = '';
      if (modal.kind === 'user') url = `./api/admin/user?id=${encodeURIComponent(modal.id)}`;
      else if (modal.kind === 'invite') url = `./api/admin/invites?code=${encodeURIComponent(modal.id)}`;
      else url = `./api/admin/clients?client_id=${encodeURIComponent(modal.id)}`;

      const res = await fetch(url, { method: 'DELETE' });
      const data = await res.json();
      if (!res.ok || data.ok === false) {
        setModalErr(data.error || (zh ? '删除操作失败' : 'Delete failed'));
        return;
      }
      await refreshAdmin();
      closeModal();
      showNotice(zh ? `已删除 ${modal.label}` : `Deleted ${modal.label}`);
    } finally {
      setModalBusy(false);
    }
  };

  const modeBadge = (mode: RegistrationMode) => {
    if (mode === 'open') {
      return (
        <span className="badge-soft badge-soft-ok">
          <i className="bi bi-unlock" />
          {zh ? '开放注册' : 'OPEN'}
        </span>
      );
    }
    if (mode === 'invite') {
      return (
        <span className="badge-soft badge-soft-accent">
          <i className="bi bi-ticket-perforated" />
          {zh ? '邀请码注册' : 'INVITE'}
        </span>
      );
    }
    return (
      <span className="badge-soft badge-soft-err">
        <i className="bi bi-lock" />
        {zh ? '关闭注册' : 'CLOSED'}
      </span>
    );
  };

  const isAuthPage =
    !loading && (route.view === 'authorize' || !user || route.view === 'login' || route.view === 'register' || route.view === 'reset');

  return (
    <div className="min-vh-100 d-flex flex-column">
      {isAuthPage ? (
        <>
          <video className="bg-video" autoPlay muted loop playsInline poster="./static/login-bg.webp">
            <source src="./static/login-bg.mp4" type="video/mp4" />
          </video>
          <div className="bg-overlay" />

          <div className="auth-float-controls">
            {user && (
              <button
                type="button"
                onClick={() => navigate('#/')}
                className="auth-float-btn"
              >
                <i className="bi bi-person-badge" />
                <span>{zh ? '返回中心' : 'Hub'}</span>
              </button>
            )}
            <button
              type="button"
              onClick={() => setLang(zh ? 'en' : 'zh')}
              className="auth-float-btn"
              title={zh ? 'Switch Language' : '切换语言'}
            >
              <span>{zh ? 'EN' : '中'}</span>
            </button>
            <button
              type="button"
              onClick={() => setDark(!dark)}
              className="auth-float-btn"
              title={dark ? (zh ? '切换浅色模式' : 'Light Mode') : zh ? '切换深色模式' : 'Dark Mode'}
            >
              <i className={`bi ${dark ? 'bi-sun-fill text-warning' : 'bi-moon-stars-fill'}`} />
            </button>
          </div>

          <main className="auth-shell">
            {route.view === 'authorize' ? (
              user ? (
                <div className="auth-card">
                  <div className="p-4 p-sm-5">
                    <div className="text-center">
                      <div className="auth-logo">
                        <img
                          src="./static/kitty-icon.png"
                          alt=""
                          onError={(e) => {
                            e.currentTarget.style.display = 'none';
                          }}
                        />
                      </div>
                      <div className="auth-title">{zh ? '授权登录确认' : 'Authorize Application'}</div>
                      <div className="auth-sub">
                        {zh
                          ? `应用「${oauthClientName}」请求访问你的 ${config.site_title} 身份信息`
                          : `Application "${oauthClientName}" is requesting access to your ${config.site_title} identity.`}
                      </div>
                    </div>
                    <div
                      className="p-3 rounded-3 border font-mono-num small mb-3"
                      style={{ background: 'rgba(255,255,255,0.06)', borderColor: 'rgba(255,255,255,0.18)' }}
                    >
                      <div className="d-flex align-items-center gap-2">
                        <i className="bi bi-person-circle" style={{ color: '#EC407A' }} />
                        <span>
                          {user.display_name} (@{user.username})
                        </span>
                      </div>
                      <div className="d-flex align-items-center gap-2 opacity-75 mt-1">
                        <i className="bi bi-envelope" />
                        <span>{user.email}</span>
                      </div>
                    </div>
                    {err && <div className="alert alert-danger py-2 small">{err}</div>}
                    <div className="d-flex gap-2">
                      <button type="button" onClick={handleApproveOAuth} className="btn auth-btn flex-grow-1">
                        {zh ? '同意并继续' : 'Approve & Continue'}
                      </button>
                      <button type="button" onClick={() => navigate('#/')} className="btn btn-outline-light rounded-3">
                        {zh ? '取消' : 'Cancel'}
                      </button>
                    </div>
                  </div>
                </div>
              ) : (
                <div className="auth-card">
                  <div className="p-4 p-sm-5 text-center">
                    <div className="auth-logo">
                      <img
                        src="./static/kitty-icon.png"
                        alt=""
                        onError={(e) => {
                          e.currentTarget.style.display = 'none';
                        }}
                      />
                    </div>
                    <div className="auth-title">{zh ? '需要登录授权' : 'Sign In Required'}</div>
                    <div className="auth-sub">
                      {zh
                        ? '请先登录 1x2y 统一账号，再授权应用访问你的身份信息。'
                        : 'Please sign in first to authorize this application.'}
                    </div>
                    <button
                      type="button"
                      onClick={() => navigate(`#/login?return_to=${encodeURIComponent(window.location.href)}`)}
                      className="btn auth-btn w-100"
                    >
                      {zh ? '前往登录' : 'Sign In'}
                    </button>
                  </div>
                </div>
              )
            ) : route.view === 'reset' ? (
              <div className="auth-card">
                <div className="p-4 p-sm-5">
                  <div className="text-center">
                    <div className="auth-logo">
                      <img
                        src="./static/kitty-icon.png"
                        alt=""
                        onError={(e) => {
                          e.currentTarget.style.display = 'none';
                        }}
                      />
                    </div>
                    <div className="auth-title">{zh ? '忘记密码' : 'Reset Password'}</div>
                    <div className="auth-sub">
                      {zh ? '接收 6 位邮箱验证码，重置后旧会话自动失效' : 'Receive a 6-digit email code to set a new password'}
                    </div>
                  </div>
                  <form onSubmit={handleResetPassword}>
                    {notice && <div className="alert alert-success py-2 small">{notice}</div>}
                    {err && <div className="alert alert-danger py-2 small">{err}</div>}
                    {config.email_enabled === false ? (
                      <div className="alert alert-warning py-2 small mb-3">
                        {zh
                          ? '当前服务器未配置 Resend 邮件服务，请联系管理员协助重置密码。'
                          : 'Email service is not configured on this server.'}
                      </div>
                    ) : (
                      <>
                        <div className="input-group mb-3">
                          <span className="input-group-text">
                            <i className="bi bi-envelope" />
                          </span>
                          <input
                            type="email"
                            value={resetEmail}
                            onChange={(e) => setResetEmail(e.target.value)}
                            placeholder={zh ? '注册电子邮箱' : 'Registered email'}
                            className="form-control"
                            required
                          />
                        </div>
                        <div className="input-group mb-3">
                          <span className="input-group-text">
                            <i className="bi bi-shield-check" />
                          </span>
                          <input
                            value={resetCode}
                            onChange={(e) => setResetCode(e.target.value)}
                            placeholder={zh ? '6 位邮箱验证码' : '6-digit email code'}
                            maxLength={6}
                            className="form-control font-mono-num"
                            required
                          />
                          <button
                            type="button"
                            disabled={sendingCode || resetCooldown > 0 || !resetEmail.trim()}
                            onClick={() => sendVerifyCode(resetEmail, 'reset')}
                            className="btn auth-code-btn"
                          >
                            {resetCooldown > 0 ? `${resetCooldown}s` : zh ? '发送验证码' : 'Send Code'}
                          </button>
                        </div>
                        <div className="input-group mb-3">
                          <span className="input-group-text">
                            <i className="bi bi-lock" />
                          </span>
                          <input
                            type="password"
                            value={resetNewPass}
                            onChange={(e) => setResetNewPass(e.target.value)}
                            placeholder={zh ? '设置新密码（至少 6 位）' : 'New password (min 6 chars)'}
                            className="form-control"
                            required
                          />
                        </div>
                        <button type="submit" className="btn auth-btn w-100">
                          {zh ? '确认重置密码' : 'Reset Password'}
                        </button>
                      </>
                    )}
                    <div className="text-center mt-3">
                      <button
                        type="button"
                        onClick={() => navigate(returnTo ? `#/login?return_to=${encodeURIComponent(returnTo)}` : '#/login')}
                        className="btn btn-link auth-link p-0"
                      >
                        {zh ? '返回登录' : 'Back to Login'}
                      </button>
                    </div>
                  </form>
                </div>
              </div>
            ) : route.view === 'register' ? (
              <div className="auth-card">
                <div className="p-4 p-sm-5">
                  <div className="text-center">
                    <div className="auth-logo">
                      <img
                        src="./static/kitty-icon.png"
                        alt=""
                        onError={(e) => {
                          e.currentTarget.style.display = 'none';
                        }}
                      />
                    </div>
                    <div className="auth-title">{zh ? '注册账号' : 'Create Account'}</div>
                    <div className="auth-sub">{config.site_subtitle}</div>
                  </div>
                  {notice && <div className="alert alert-success py-2 small">{notice}</div>}
                  {err && <div className="alert alert-danger py-2 small">{err}</div>}
                  {config.registration_mode === 'closed' ? (
                    <div className="alert alert-danger py-2 small mb-3">
                      {zh
                        ? '当前管理员已关闭新用户注册，请联系管理员开启或提供账号。'
                        : 'Registration is currently closed by administrator.'}
                    </div>
                  ) : (
                    <form onSubmit={handleRegister}>
                      <div className="input-group mb-3">
                        <span className="input-group-text">
                          <i className="bi bi-person" />
                        </span>
                        <input
                          value={regUser}
                          onChange={(e) => setRegUser(e.target.value)}
                          placeholder={zh ? '用户名（3-24 位字母/数字/_/-）' : 'Username (3-24 chars)'}
                          className="form-control font-mono-num"
                          required
                        />
                      </div>
                      <div className="input-group mb-3">
                        <span className="input-group-text">
                          <i className="bi bi-envelope" />
                        </span>
                        <input
                          type="email"
                          value={regEmail}
                          onChange={(e) => setRegEmail(e.target.value)}
                          placeholder={zh ? '电子邮箱' : 'Email address'}
                          className="form-control"
                          required
                        />
                      </div>
                      {config.email_enabled && config.require_email_verify && (
                        <div className="input-group mb-3">
                          <span className="input-group-text">
                            <i className="bi bi-shield-check" />
                          </span>
                          <input
                            value={regCode}
                            onChange={(e) => setRegCode(e.target.value)}
                            placeholder={zh ? '6 位邮箱验证码' : '6-digit email code'}
                            maxLength={6}
                            className="form-control font-mono-num"
                            required
                          />
                          <button
                            type="button"
                            disabled={sendingCode || regCooldown > 0 || !regEmail.trim()}
                            onClick={() => sendVerifyCode(regEmail, 'register')}
                            className="btn auth-code-btn"
                          >
                            {regCooldown > 0 ? `${regCooldown}s` : zh ? '发送验证码' : 'Send Code'}
                          </button>
                        </div>
                      )}
                      <div className="input-group mb-3">
                        <span className="input-group-text">
                          <i className="bi bi-card-text" />
                        </span>
                        <input
                          value={regDisplay}
                          onChange={(e) => setRegDisplay(e.target.value)}
                          placeholder={zh ? '显示昵称（可选）' : 'Display name (optional)'}
                          className="form-control"
                        />
                      </div>
                      <div className="input-group mb-3">
                        <span className="input-group-text">
                          <i className="bi bi-lock" />
                        </span>
                        <input
                          type="password"
                          value={regPass}
                          onChange={(e) => setRegPass(e.target.value)}
                          placeholder={zh ? '密码（至少 6 位）' : 'Password (min 6 chars)'}
                          className="form-control"
                          required
                        />
                      </div>
                      {config.registration_mode === 'invite' && (
                        <div className="input-group mb-3">
                          <span className="input-group-text">
                            <i className="bi bi-key" />
                          </span>
                          <input
                            value={regInvite}
                            onChange={(e) => setRegInvite(e.target.value)}
                            placeholder={zh ? '注册邀请码（必填）' : 'Invite code (required)'}
                            className="form-control font-mono-num"
                            required
                          />
                        </div>
                      )}
                      <button type="submit" className="btn auth-btn w-100">
                        {zh ? '注册' : 'Register'}
                      </button>
                    </form>
                  )}
                  <div className="text-center mt-3">
                    <button
                      type="button"
                      onClick={() => navigate(returnTo ? `#/login?return_to=${encodeURIComponent(returnTo)}` : '#/login')}
                      className="btn btn-link auth-link p-0"
                    >
                      {zh ? '返回登录' : 'Back to Login'}
                    </button>
                  </div>
                </div>
              </div>
            ) : (
              <div className="auth-card">
                <div className="p-4 p-sm-5">
                  <div className="text-center">
                    <div className="auth-logo">
                      <img
                        src="./static/kitty-icon.png"
                        alt=""
                        onError={(e) => {
                          e.currentTarget.style.display = 'none';
                        }}
                      />
                    </div>
                    <div className="auth-title">{config.site_title}</div>
                    <div className="auth-sub">{config.site_subtitle}</div>
                  </div>
                  <form onSubmit={handleLogin}>
                    {notice && <div className="alert alert-success py-2 small">{notice}</div>}
                    {err && <div className="alert alert-danger py-2 small">{err}</div>}
                    <div className="input-group mb-3">
                      <span className="input-group-text">
                        <i className="bi bi-person" />
                      </span>
                      <input
                        value={loginId}
                        onChange={(e) => setLoginId(e.target.value)}
                        placeholder={zh ? '用户名或邮箱' : 'Username or Email'}
                        className="form-control"
                        autoComplete="username"
                        autoFocus
                        required
                      />
                    </div>
                    <div className="input-group mb-3">
                      <span className="input-group-text">
                        <i className="bi bi-lock" />
                      </span>
                      <input
                        type="password"
                        value={password}
                        onChange={(e) => setPassword(e.target.value)}
                        placeholder={zh ? '请输入密码' : 'Enter password'}
                        className="form-control"
                        autoComplete="current-password"
                        required
                      />
                    </div>
                    <div className="d-flex gap-2 mb-3">
                      <div className="input-group flex-grow-1">
                        <span className="input-group-text">
                          <i className="bi bi-shield-check" />
                        </span>
                        <input
                          value={loginCaptcha}
                          onChange={(e) => setLoginCaptcha(e.target.value)}
                          placeholder={zh ? '验证码' : 'Captcha'}
                          autoComplete="off"
                          autoCapitalize="characters"
                          maxLength={6}
                          className="form-control font-mono-num"
                          required
                        />
                      </div>
                      <img
                        className="cap-img"
                        src={`./api/captcha?t=${captchaNonce}`}
                        alt={zh ? '验证码' : 'Captcha'}
                        title={zh ? '点击刷新验证码' : 'Click to refresh captcha'}
                        onClick={() => {
                          setLoginCaptcha('');
                          setCaptchaNonce(Date.now());
                        }}
                      />
                    </div>
                    <button type="submit" className="btn auth-btn w-100">
                      {zh ? '登录' : 'Log In'}
                    </button>
                    <div className="text-center mt-3">
                      {config.registration_mode !== 'closed' && (
                        <>
                          <button
                            type="button"
                            onClick={() =>
                              navigate(returnTo ? `#/register?return_to=${encodeURIComponent(returnTo)}` : '#/register')
                            }
                            className="btn btn-link auth-link p-0 align-baseline"
                          >
                            {zh ? '注册账号' : 'Create Account'}
                          </button>
                          <span className="mx-2 opacity-50">·</span>
                        </>
                      )}
                      <button
                        type="button"
                        onClick={() => navigate('#/reset')}
                        className="btn btn-link auth-link p-0 align-baseline"
                      >
                        {zh ? '忘记密码' : 'Forgot Password'}
                      </button>
                    </div>
                    <div className="text-center mt-2">
                      <a className="auth-link fs-4" href="https://t.me/KIRBYOFPOPSTAR" target="_blank" rel="noreferrer" title="Telegram">
                        <i className="bi bi-telegram" />
                      </a>
                      <span className="mx-3" />
                      <a className="auth-link fs-4" href="https://x.com/capybalago" target="_blank" rel="noreferrer" title="X">
                        <i className="bi bi-twitter-x" />
                      </a>
                      <span className="mx-3" />
                      <a
                        className="auth-link fs-4"
                        href="https://github.com/lotus8777/multi-sub-group-manager"
                        target="_blank"
                        rel="noreferrer"
                        title="GitHub"
                      >
                        <i className="bi bi-github" />
                      </a>
                    </div>
                  </form>
                </div>
              </div>
            )}
          </main>
        </>
      ) : (
        <>
          {/* Frosted Glass Console Header */}
          <header className="panel-header">
            <a
              href="#/"
              onClick={(e) => {
                e.preventDefault();
                navigate('#/');
              }}
              className="logo-pill"
            >
              <span className="logo-icon-box">
                <i className="bi bi-shield-lock-fill" />
              </span>
              <span>{config.site_title}</span>
              <span className="badge-soft badge-soft-muted d-none d-lg-inline-flex">{config.site_subtitle}</span>
            </a>

            {user ? (
              <nav className="panel-links panel-links-header justify-self-center">
                <button
                  type="button"
                  onClick={() => navigate('#/')}
                  className={`panel-link ${route.view === 'hub' ? 'active' : ''}`}
                >
                  <i className="bi bi-person-badge" />
                  <span>{zh ? '用户中心' : 'Hub'}</span>
                </button>
                {user?.role === 'admin' && (
                  <button
                    type="button"
                    onClick={() => navigate('#/admin')}
                    className={`panel-link ${route.view === 'admin' ? 'active' : ''}`}
                  >
                    <i className="bi bi-sliders" />
                    <span>{zh ? '管理后台' : 'Admin'}</span>
                  </button>
                )}
              </nav>
            ) : (
              <div />
            )}

            <div className="header-actions">
              {user && (
                <span className="user-chip d-none d-md-inline-flex font-mono-num">
                  <i className="bi bi-person-circle text-primary" />
                  <span>@{user.username}</span>
                </span>
              )}
              <button
                type="button"
                onClick={() => setLang(zh ? 'en' : 'zh')}
                className="circle-btn"
                title={zh ? 'Switch Language' : '切换语言'}
              >
                <span>{zh ? 'EN' : '中'}</span>
              </button>
              <button
                type="button"
                onClick={() => setDark(!dark)}
                className="circle-btn"
                title={dark ? (zh ? '切换浅色模式' : 'Light Mode') : zh ? '切换深色模式' : 'Dark Mode'}
              >
                <i className={`bi ${dark ? 'bi-sun-fill text-warning' : 'bi-moon-stars-fill text-primary'}`} />
              </button>
              {user && (
                <button
                  type="button"
                  onClick={handleLogout}
                  className="circle-btn circle-btn-danger"
                  title={zh ? '退出登录' : 'Sign Out'}
                >
                  <i className="bi bi-box-arrow-right" />
                </button>
              )}
            </div>
          </header>

          {/* Main Content */}
          <main className="container py-4 flex-grow-1" style={{ maxWidth: '1240px' }}>
            {notice && (
              <div className="alert alert-success alert-dismissible fade show d-flex align-items-center gap-2 shadow-sm" role="alert">
                <i className="bi bi-check-circle-fill" />
                <span>{notice}</span>
                <button type="button" className="btn-close" aria-label="Close" onClick={() => setNotice('')} />
              </div>
            )}
            {err && (
              <div className="alert alert-danger alert-dismissible fade show d-flex align-items-center gap-2 shadow-sm" role="alert">
                <i className="bi bi-exclamation-triangle-fill" />
                <span>{err}</span>
                <button type="button" className="btn-close" aria-label="Close" onClick={() => setErr('')} />
              </div>
            )}

            {loading ? (
              <div className="text-center py-5 text-body-secondary">
                <div className="spinner-border spinner-border-sm me-2" role="status" />
                <span>{zh ? '加载中...' : 'Loading...'}</span>
              </div>
            ) : route.view === 'admin' && user?.role === 'admin' ? (
          <div className="vstack gap-3">
            {/* Clickable KPI Strip */}
            <div className="kpi-grid">
              <button
                type="button"
                onClick={() => setAdminTab('users')}
                className="kpi-card kpi-card-clickable"
              >
                <div className="kpi-title">
                  <span>{zh ? '注册用户总数' : 'Total Users'}</span>
                  <i className="bi bi-people text-primary" />
                </div>
                <div className="kpi-val font-mono-num">{overview?.users.length ?? '—'}</div>
                <div className="kpi-sub">{zh ? '点击管理账号权限与状态' : 'Click to manage accounts'}</div>
              </button>
              <button
                type="button"
                onClick={() => setAdminTab('invites')}
                className="kpi-card kpi-card-clickable kpi-ok"
              >
                <div className="kpi-title">
                  <span>{zh ? '邀请码数量' : 'Invite Codes'}</span>
                  <i className="bi bi-ticket-perforated text-success" />
                </div>
                <div className="kpi-val font-mono-num">{overview?.invites.length ?? '—'}</div>
                <div className="kpi-sub">{zh ? '控制外部注册入口' : 'Registration invite tokens'}</div>
              </button>
              <button
                type="button"
                onClick={() => setAdminTab('clients')}
                className="kpi-card kpi-card-clickable kpi-info"
              >
                <div className="kpi-title">
                  <span>{zh ? 'OAuth 接入应用' : 'OAuth Clients'}</span>
                  <i className="bi bi-app-indicator text-info" />
                </div>
                <div className="kpi-val font-mono-num">{overview?.clients.length ?? '—'}</div>
                <div className="kpi-sub">{zh ? '统一身份认证应用列表' : 'OIDC / OAuth2 integrations'}</div>
              </button>
              <button
                type="button"
                onClick={() => setAdminTab('settings')}
                className={`kpi-card kpi-card-clickable ${overview?.config.email_enabled ? 'kpi-ok' : 'kpi-warn'}`}
              >
                <div className="kpi-title">
                  <span>{zh ? 'Resend 邮件服务' : 'Resend Mailer'}</span>
                  <i className="bi bi-envelope-check text-warning" />
                </div>
                <div className="kpi-val">
                  {overview ? (overview.config.email_enabled ? (zh ? '已启用' : 'Active') : zh ? '未配置' : 'Off') : '—'}
                </div>
                <div className="kpi-sub">
                  {overview?.config.require_email_verify
                    ? zh
                      ? '注册强制邮箱验证'
                      : 'Email verify required'
                    : zh
                    ? '未开启注册邮箱校验'
                    : 'Verify optional'}
                </div>
              </button>
            </div>

            {/* Pill Navigation Bar */}
            <div>
              <div className="panel-links">
                <button
                  type="button"
                  onClick={() => setAdminTab('settings')}
                  className={`panel-link ${adminTab === 'settings' ? 'active' : ''}`}
                >
                  <i className="bi bi-sliders" />
                  <span>{zh ? '全局配置' : 'Settings'}</span>
                </button>
                <button
                  type="button"
                  onClick={() => setAdminTab('users')}
                  className={`panel-link ${adminTab === 'users' ? 'active' : ''}`}
                >
                  <i className="bi bi-people" />
                  <span>{zh ? '用户管理' : 'Users'}</span>
                  <span className="badge-soft badge-soft-muted">{overview?.users.length ?? 0}</span>
                </button>
                <button
                  type="button"
                  onClick={() => setAdminTab('invites')}
                  className={`panel-link ${adminTab === 'invites' ? 'active' : ''}`}
                >
                  <i className="bi bi-ticket-perforated" />
                  <span>{zh ? '邀请码' : 'Invites'}</span>
                  <span className="badge-soft badge-soft-muted">{overview?.invites.length ?? 0}</span>
                </button>
                <button
                  type="button"
                  onClick={() => setAdminTab('clients')}
                  className={`panel-link ${adminTab === 'clients' ? 'active' : ''}`}
                >
                  <i className="bi bi-app-indicator" />
                  <span>{zh ? 'OAuth 应用' : 'OAuth Clients'}</span>
                  <span className="badge-soft badge-soft-muted">{overview?.clients.length ?? 0}</span>
                </button>
                <button
                  type="button"
                  onClick={() => setAdminTab('logs')}
                  className={`panel-link ${adminTab === 'logs' ? 'active' : ''}`}
                >
                  <i className="bi bi-journal-text" />
                  <span>{zh ? '审计日志' : 'Audit Logs'}</span>
                  <span className="badge-soft badge-soft-muted">{overview?.audit_logs.length ?? 0}</span>
                </button>
              </div>
            </div>

            {/* Table Content */}
            {!overview ? (
              <div className="card">
                <div className="card-body text-center py-4 text-body-secondary">
                  <div className="spinner-border spinner-border-sm me-2" role="status" />
                  <span>{zh ? '正在加载管理数据...' : 'Loading admin data...'}</span>
                </div>
              </div>
            ) : adminTab === 'settings' ? (
              <div className="card">
                <div className="card-header d-flex flex-wrap align-items-center justify-content-between gap-2">
                  <div>
                    <div className="fw-semibold d-flex align-items-center gap-2">
                      <i className="bi bi-gear text-primary" />
                      <span>{zh ? '全局配置与邮件服务' : 'Global Settings & Email Service'}</span>
                    </div>
                    <div className="impact-note">
                      <i className="bi bi-info-circle" />
                      <span>{zh ? '展示站点标题、注册准入与 Resend 验证开关（全部通过弹窗修改）' : 'Site identity, registration policy, and Resend settings'}</span>
                    </div>
                  </div>
                  <div className="d-flex gap-2">
                    {overview.config.email_enabled && (
                      <button
                        type="button"
                        onClick={openTestEmailModal}
                        className="btn btn-sm btn-outline-success d-inline-flex align-items-center gap-1"
                      >
                        <i className="bi bi-send" />
                        <span>{zh ? '发送测试邮件' : 'Send Test Email'}</span>
                      </button>
                    )}
                    <button
                      type="button"
                      onClick={openEditSettingsModal}
                      className="btn btn-sm btn-primary d-inline-flex align-items-center gap-1"
                    >
                      <i className="bi bi-sliders" />
                      <span>{zh ? '修改配置' : 'Edit Settings'}</span>
                    </button>
                  </div>
                </div>
                <div className="table-responsive">
                  <table className="table table-hover align-middle">
                    <thead>
                      <tr>
                        <th style={{ width: '260px' }}>{zh ? '配置项' : 'Setting'}</th>
                        <th>{zh ? '当前值' : 'Current Value'}</th>
                      </tr>
                    </thead>
                    <tbody>
                      <tr>
                        <td className="text-body-secondary">{zh ? '站点标题' : 'Site Title'}</td>
                        <td className="fw-semibold">{overview.config.site_title}</td>
                      </tr>
                      <tr>
                        <td className="text-body-secondary">{zh ? '站点副标题' : 'Site Subtitle'}</td>
                        <td>{overview.config.site_subtitle}</td>
                      </tr>
                      <tr>
                        <td className="text-body-secondary">{zh ? '注册策略' : 'Registration Mode'}</td>
                        <td>{modeBadge(overview.config.registration_mode)}</td>
                      </tr>
                      <tr>
                        <td className="text-body-secondary">{zh ? 'Resend 邮件服务' : 'Resend Mail Service'}</td>
                        <td>
                          {overview.config.email_enabled ? (
                            <span className="badge-soft badge-soft-ok">
                              <i className="bi bi-check-circle" />
                              {zh ? '已启用' : 'Enabled'}
                            </span>
                          ) : (
                            <span className="badge-soft badge-soft-muted">
                              <i className="bi bi-dash-circle" />
                              {zh ? '未配置' : 'Not Configured'}
                            </span>
                          )}
                        </td>
                      </tr>
                      <tr>
                        <td className="text-body-secondary">{zh ? '注册强制邮箱验证码' : 'Require Email Verification'}</td>
                        <td>
                          {overview.config.require_email_verify ? (
                            <span className="badge-soft badge-soft-accent">
                              <i className="bi bi-shield-check" />
                              {zh ? '已开启' : 'Enabled'}
                            </span>
                          ) : (
                            <span className="badge-soft badge-soft-muted">
                              <i className="bi bi-shield" />
                              {zh ? '已关闭' : 'Disabled'}
                            </span>
                          )}
                        </td>
                      </tr>
                    </tbody>
                  </table>
                </div>
              </div>
            ) : adminTab === 'users' ? (
              <div className="card">
                <div className="card-header d-flex flex-wrap align-items-center justify-content-between gap-2">
                  <div>
                    <div className="fw-semibold d-flex align-items-center gap-2">
                      <i className="bi bi-people text-primary" />
                      <span>{zh ? '用户列表' : 'Users'}</span>
                    </div>
                    <div className="impact-note">
                      <i className="bi bi-info-circle" />
                      <span>{zh ? '共 ' + overview.users.length + ' 个统一身份账号，支持弹窗调整角色或停用' : `${overview.users.length} accounts`}</span>
                    </div>
                  </div>
                </div>
                <div className="table-responsive">
                  <table className="table table-hover align-middle">
                    <thead>
                      <tr>
                        <th>ID</th>
                        <th>{zh ? '用户名' : 'Username'}</th>
                        <th>{zh ? '显示昵称' : 'Display Name'}</th>
                        <th>{zh ? '邮箱' : 'Email'}</th>
                        <th>{zh ? '邮箱状态' : 'Verified'}</th>
                        <th>{zh ? '角色' : 'Role'}</th>
                        <th>{zh ? '状态' : 'Status'}</th>
                        <th>{zh ? '最近登录' : 'Last Login'}</th>
                        <th className="text-end">{zh ? '操作' : 'Actions'}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {overview.users.map((u) => (
                        <tr key={u.id}>
                          <td className="font-mono-num text-body-secondary">{u.id}</td>
                          <td className="font-mono-num fw-semibold">{u.username}</td>
                          <td>{u.display_name}</td>
                          <td className="font-mono-num small">{u.email}</td>
                          <td>
                            {u.email_verified ? (
                              <span className="badge-soft badge-soft-ok">
                                <i className="bi bi-check-circle" />
                                {zh ? '已验证' : 'Verified'}
                              </span>
                            ) : (
                              <span className="badge-soft badge-soft-muted">{zh ? '未验证' : 'Unverified'}</span>
                            )}
                          </td>
                          <td>
                            <span className={`badge-soft ${u.role === 'admin' ? 'badge-soft-accent' : 'badge-soft-muted'}`}>
                              {u.role}
                            </span>
                          </td>
                          <td>
                            <span className={`badge-soft ${u.status === 'active' ? 'badge-soft-ok' : 'badge-soft-err'}`}>
                              {u.status}
                            </span>
                          </td>
                          <td className="font-mono-num small text-body-secondary">{formatTs(u.last_login_at)}</td>
                          <td className="text-end text-nowrap">
                            <button
                              type="button"
                              onClick={() => openEditUserModal(u)}
                              className="btn btn-sm btn-outline-primary me-1"
                              title={zh ? '编辑用户' : 'Edit User'}
                            >
                              <i className="bi bi-pencil-square me-1" />
                              {zh ? '编辑' : 'Edit'}
                            </button>
                            {u.username !== user.username && (
                              <button
                                type="button"
                                onClick={() =>
                                  setModal({
                                    type: 'confirmDelete',
                                    kind: 'user',
                                    id: String(u.id),
                                    label: `@${u.username}`,
                                  })
                                }
                                className="btn btn-sm btn-outline-danger"
                                title={zh ? '删除用户' : 'Delete User'}
                              >
                                <i className="bi bi-trash" />
                              </button>
                            )}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              </div>
            ) : adminTab === 'invites' ? (
              <div className="card">
                <div className="card-header d-flex flex-wrap align-items-center justify-content-between gap-2">
                  <div>
                    <div className="fw-semibold d-flex align-items-center gap-2">
                      <i className="bi bi-ticket-perforated text-primary" />
                      <span>{zh ? '邀请码管理' : 'Invite Codes'}</span>
                    </div>
                    <div className="impact-note">
                      <i className="bi bi-info-circle" />
                      <span>{zh ? '可一键复制带邀请码的注册直达链接' : 'Copy direct signup URLs with embedded invite code'}</span>
                    </div>
                  </div>
                  <button
                    type="button"
                    onClick={openCreateInviteModal}
                    className="btn btn-sm btn-primary d-inline-flex align-items-center gap-1"
                  >
                    <i className="bi bi-plus-lg" />
                    <span>{zh ? '新增邀请码' : 'New Invite'}</span>
                  </button>
                </div>
                <div className="table-responsive">
                  <table className="table table-hover align-middle">
                    <thead>
                      <tr>
                        <th>{zh ? '邀请码' : 'Code'}</th>
                        <th>{zh ? '已用 / 上限' : 'Uses'}</th>
                        <th>{zh ? '过期时间' : 'Expires'}</th>
                        <th>{zh ? '备注' : 'Note'}</th>
                        <th>{zh ? '创建者' : 'Created By'}</th>
                        <th className="text-end">{zh ? '操作' : 'Actions'}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {overview.invites.length === 0 ? (
                        <tr>
                          <td colSpan={6} className="text-center py-4 text-body-secondary">
                            {zh ? '暂无邀请码，点击右上角「新增邀请码」创建' : 'No invite codes'}
                          </td>
                        </tr>
                      ) : (
                        overview.invites.map((inv) => {
                          const link = `${window.location.origin}/#/register?invite=${inv.code}`;
                          const copied = copiedKey === `inv:${inv.code}`;
                          return (
                            <tr key={inv.code}>
                              <td className="font-mono-num fw-semibold text-primary">{inv.code}</td>
                              <td className="font-mono-num">
                                <span className="badge-soft badge-soft-muted">
                                  {inv.uses} / {inv.max_uses || '∞'}
                                </span>
                              </td>
                              <td className="font-mono-num small text-body-secondary">
                                {formatTs(inv.expires_at, zh ? '永不过期' : 'Never')}
                              </td>
                              <td>{inv.note || '-'}</td>
                              <td className="font-mono-num small">{inv.created_by}</td>
                              <td className="text-end text-nowrap">
                                <button
                                  type="button"
                                  onClick={() => copyText(`inv:${inv.code}`, link)}
                                  className="btn btn-sm btn-outline-secondary me-1"
                                >
                                  <i className={`bi ${copied ? 'bi-check2 text-success' : 'bi-clipboard'} me-1`} />
                                  {copied ? (zh ? '已复制' : 'Copied') : zh ? '复制链接' : 'Copy URL'}
                                </button>
                                <button
                                  type="button"
                                  onClick={() =>
                                    setModal({
                                      type: 'confirmDelete',
                                      kind: 'invite',
                                      id: inv.code,
                                      label: inv.code,
                                    })
                                  }
                                  className="btn btn-sm btn-outline-danger"
                                  title={zh ? '删除邀请码' : 'Delete Invite'}
                                >
                                  <i className="bi bi-trash" />
                                </button>
                              </td>
                            </tr>
                          );
                        })
                      )}
                    </tbody>
                  </table>
                </div>
              </div>
            ) : adminTab === 'clients' ? (
              <div className="card">
                <div className="card-header d-flex flex-wrap align-items-center justify-content-between gap-2">
                  <div>
                    <div className="fw-semibold d-flex align-items-center gap-2">
                      <i className="bi bi-app-indicator text-primary" />
                      <span>{zh ? 'OAuth2 / OIDC 接入应用' : 'OAuth2 / OIDC Clients'}</span>
                    </div>
                    <div className="impact-note">
                      <i className="bi bi-info-circle" />
                      <span>{zh ? '管理第三方 OAuth2 / OIDC 接入凭据与回调白名单' : 'Manage OAuth2 client IDs, secrets, and redirect URIs'}</span>
                    </div>
                  </div>
                  <button
                    type="button"
                    onClick={openCreateClientModal}
                    className="btn btn-sm btn-primary d-inline-flex align-items-center gap-1"
                  >
                    <i className="bi bi-plus-lg" />
                    <span>{zh ? '新增应用' : 'New Client'}</span>
                  </button>
                </div>
                <div className="table-responsive">
                  <table className="table table-hover align-middle">
                    <thead>
                      <tr>
                        <th>{zh ? '应用名称' : 'Name'}</th>
                        <th>Client ID</th>
                        <th>Client Secret</th>
                        <th>{zh ? '回调 URL' : 'Redirect URIs'}</th>
                        <th className="text-end">{zh ? '操作' : 'Actions'}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {overview.clients.length === 0 ? (
                        <tr>
                          <td colSpan={5} className="text-center py-4 text-body-secondary">
                            {zh ? '暂无接入应用，点击右上角「新增应用」创建' : 'No OAuth clients'}
                          </td>
                        </tr>
                      ) : (
                        overview.clients.map((c: OAuthClient) => {
                          const secCopied = copiedKey === `sec:${c.client_id}`;
                          return (
                            <tr key={c.client_id}>
                              <td className="fw-semibold">{c.name}</td>
                              <td className="font-mono-num small text-primary">{c.client_id}</td>
                              <td className="font-mono-num small">
                                <span className="me-2">{c.client_secret || '-'}</span>
                                {c.client_secret && (
                                  <button
                                    type="button"
                                    onClick={() => copyText(`sec:${c.client_id}`, c.client_secret || '')}
                                    className="btn btn-sm btn-outline-secondary py-0 px-1"
                                    title={zh ? '复制 Secret' : 'Copy Secret'}
                                  >
                                    <i className={`bi ${secCopied ? 'bi-check2 text-success' : 'bi-clipboard'}`} />
                                  </button>
                                )}
                              </td>
                              <td className="font-mono-num small text-body-secondary">{c.redirect_uris}</td>
                              <td className="text-end">
                                <button
                                  type="button"
                                  onClick={() =>
                                    setModal({
                                      type: 'confirmDelete',
                                      kind: 'client',
                                      id: c.client_id,
                                      label: c.name,
                                    })
                                  }
                                  className="btn btn-sm btn-outline-danger"
                                  title={zh ? '删除应用' : 'Delete Client'}
                                >
                                  <i className="bi bi-trash" />
                                </button>
                              </td>
                            </tr>
                          );
                        })
                      )}
                    </tbody>
                  </table>
                </div>
              </div>
            ) : (
              <div className="card">
                <div className="card-header d-flex align-items-center justify-content-between">
                  <div>
                    <div className="fw-semibold d-flex align-items-center gap-2">
                      <i className="bi bi-journal-text text-primary" />
                      <span>{zh ? '最近审计日志' : 'Recent Audit Logs'}</span>
                    </div>
                    <div className="impact-note">
                      <i className="bi bi-info-circle" />
                      <span>{zh ? '记录登录、注册、配置变更与密码重置事件（最多展示 40 条）' : 'Latest 40 authentication & admin events'}</span>
                    </div>
                  </div>
                </div>
                <div className="table-responsive">
                  <table className="table table-sm table-hover align-middle">
                    <thead>
                      <tr>
                        <th>{zh ? '时间' : 'Time'}</th>
                        <th>{zh ? '操作者' : 'Actor'}</th>
                        <th>{zh ? '事件' : 'Action'}</th>
                        <th>{zh ? '详情' : 'Detail'}</th>
                        <th>IP</th>
                      </tr>
                    </thead>
                    <tbody>
                      {overview.audit_logs.length === 0 ? (
                        <tr>
                          <td colSpan={5} className="text-center py-4 text-body-secondary">
                            {zh ? '暂无日志' : 'No logs'}
                          </td>
                        </tr>
                      ) : (
                        overview.audit_logs.map((log) => (
                          <tr key={log.id}>
                            <td className="font-mono-num small text-body-secondary text-nowrap">{formatTs(log.ts)}</td>
                            <td className="font-mono-num small fw-semibold">{log.actor}</td>
                            <td>
                              <span className="badge-soft badge-soft-accent font-mono-num">{log.action}</span>
                            </td>
                            <td className="font-mono-num small">{log.detail || '-'}</td>
                            <td className="font-mono-num small text-body-secondary">{log.ip || '-'}</td>
                          </tr>
                        ))
                      )}
                    </tbody>
                  </table>
                </div>
              </div>
            )}
          </div>
        ) : !user ? null : (
          /* User Hub — KPI Strip + Tables Only */
          <div className="vstack gap-4">
            <div className="kpi-grid">
              <div className="kpi-card kpi-ok">
                <div className="kpi-title">
                  <span>{zh ? 'SSO 会话状态' : 'SSO Session'}</span>
                  <i className="bi bi-shield-check text-success" />
                </div>
                <div className="kpi-val">{zh ? '已在线' : 'Active'}</div>
                <div className="kpi-sub font-mono-num">.1x2y.uk</div>
              </div>
              <div className="kpi-card">
                <div className="kpi-title">
                  <span>{zh ? '账号角色' : 'Account Role'}</span>
                  <i className="bi bi-person-badge text-primary" />
                </div>
                <div className="kpi-val">{user.role.toUpperCase()}</div>
                <div className="kpi-sub font-mono-num">@{user.username}</div>
              </div>
              <div className={`kpi-card ${user.email_verified ? 'kpi-ok' : 'kpi-warn'}`}>
                <div className="kpi-title">
                  <span>{zh ? '邮箱验证状态' : 'Email Status'}</span>
                  <i className="bi bi-envelope-check text-warning" />
                </div>
                <div className="kpi-val">{user.email_verified ? (zh ? '已验证' : 'Verified') : zh ? '未验证' : 'Unverified'}</div>
                <div className="kpi-sub text-truncate font-mono-num">{user.email}</div>
              </div>
              <div className="kpi-card kpi-info">
                <div className="kpi-title">
                  <span>{zh ? '生态互联服务' : 'Connected Apps'}</span>
                  <i className="bi bi-grid text-info" />
                </div>
                <div className="kpi-val font-mono-num">4</div>
                <div className="kpi-sub">{zh ? '一次登录全站通行' : 'Single sign-on enabled'}</div>
              </div>
            </div>

            <div className="card">
              <div className="card-header d-flex flex-wrap align-items-center justify-content-between gap-2">
                <div>
                  <div className="fw-semibold d-flex align-items-center gap-2">
                    <i className="bi bi-person-vcard text-primary" />
                    <span>{zh ? '账号信息' : 'Account Details'}</span>
                  </div>
                  <div className="impact-note">
                    <i className="bi bi-info-circle" />
                    <span>{zh ? '点击右侧按钮在弹窗中修改昵称、邮箱或登录密码' : 'Update display name, email, or password via modals'}</span>
                  </div>
                </div>
                <div className="d-flex gap-2">
                  <button
                    type="button"
                    onClick={openEditProfileModal}
                    className="btn btn-sm btn-outline-primary d-inline-flex align-items-center gap-1"
                  >
                    <i className="bi bi-pencil-square" />
                    <span>{zh ? '编辑资料' : 'Edit Profile'}</span>
                  </button>
                  <button
                    type="button"
                    onClick={openChangePasswordModal}
                    className="btn btn-sm btn-outline-secondary d-inline-flex align-items-center gap-1"
                  >
                    <i className="bi bi-key" />
                    <span>{zh ? '修改密码' : 'Change Password'}</span>
                  </button>
                </div>
              </div>
              <div className="table-responsive">
                <table className="table table-hover align-middle">
                  <thead>
                    <tr>
                      <th style={{ width: '240px' }}>{zh ? '字段' : 'Field'}</th>
                      <th>{zh ? '内容' : 'Value'}</th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr>
                      <td className="text-body-secondary">{zh ? '用户名' : 'Username'}</td>
                      <td className="font-mono-num fw-semibold">@{user.username}</td>
                    </tr>
                    <tr>
                      <td className="text-body-secondary">{zh ? '显示昵称' : 'Display Name'}</td>
                      <td>{user.display_name}</td>
                    </tr>
                    <tr>
                      <td className="text-body-secondary">{zh ? '电子邮箱' : 'Email'}</td>
                      <td className="font-mono-num">
                        <span className="me-2">{user.email}</span>
                        {user.email_verified ? (
                          <span className="badge-soft badge-soft-ok">
                            <i className="bi bi-check-circle" />
                            {zh ? '已验证' : 'Verified'}
                          </span>
                        ) : (
                          <span className="badge-soft badge-soft-muted">{zh ? '未验证' : 'Unverified'}</span>
                        )}
                      </td>
                    </tr>
                    <tr>
                      <td className="text-body-secondary">{zh ? '角色权限' : 'Role'}</td>
                      <td>
                        <span className={`badge-soft ${user.role === 'admin' ? 'badge-soft-accent' : 'badge-soft-muted'}`}>
                          {user.role.toUpperCase()}
                        </span>
                      </td>
                    </tr>
                    <tr>
                      <td className="text-body-secondary">{zh ? '账号状态' : 'Status'}</td>
                      <td>
                        <span className={`badge-soft ${user.status === 'active' ? 'badge-soft-ok' : 'badge-soft-err'}`}>
                          {user.status.toUpperCase()}
                        </span>
                      </td>
                    </tr>
                    <tr>
                      <td className="text-body-secondary">{zh ? '最近登录' : 'Last Login'}</td>
                      <td className="font-mono-num small text-body-secondary">{formatTs(user.last_login_at)}</td>
                    </tr>
                  </tbody>
                </table>
              </div>
            </div>

            <div className="card">
              <div className="card-header">
                <div className="fw-semibold d-flex align-items-center gap-2">
                  <i className="bi bi-grid text-primary" />
                  <span>{zh ? '关联服务与接口' : 'Connected Services'}</span>
                </div>
                <div className="impact-note">
                  <i className="bi bi-link-45deg" />
                  <span>{zh ? '以下站点共享 .1x2y.uk 统一登录态，点击即可直接进入' : 'All services below share unified .1x2y.uk SSO session'}</span>
                </div>
              </div>
              <div className="table-responsive">
                <table className="table table-hover align-middle">
                  <thead>
                    <tr>
                      <th>{zh ? '服务名称' : 'Service'}</th>
                      <th>{zh ? '地址' : 'Endpoint'}</th>
                      <th className="text-end">{zh ? '操作' : 'Action'}</th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr>
                      <td className="fw-semibold">
                        <i className="bi bi-diagram-3 text-primary me-2" />
                        {zh ? 'Sub 订阅分组管理' : 'Sub Group Manager'}
                      </td>
                      <td className="font-mono-num small text-body-secondary">https://sub.1x2y.uk/</td>
                      <td className="text-end">
                        <a href="https://sub.1x2y.uk/" className="btn btn-sm btn-outline-primary">
                          <i className="bi bi-box-arrow-up-right me-1" />
                          {zh ? '打开' : 'Open'}
                        </a>
                      </td>
                    </tr>
                    <tr>
                      <td className="fw-semibold">
                        <i className="bi bi-activity text-success me-2" />
                        {zh ? 'VPS Pulse 探针面板' : 'VPS Pulse Dashboard'}
                      </td>
                      <td className="font-mono-num small text-body-secondary">https://pulse.1x2y.uk/</td>
                      <td className="text-end">
                        <a href="https://pulse.1x2y.uk/" className="btn btn-sm btn-outline-primary">
                          <i className="bi bi-box-arrow-up-right me-1" />
                          {zh ? '打开' : 'Open'}
                        </a>
                      </td>
                    </tr>
                    <tr>
                      <td className="fw-semibold">
                        <i className="bi bi-hdd-network text-info me-2" />
                        {zh ? '挂载我的 VPS 探针' : 'Connect My VPS Node'}
                      </td>
                      <td className="font-mono-num small text-body-secondary">https://pulse.1x2y.uk/#/join</td>
                      <td className="text-end">
                        <a href="https://pulse.1x2y.uk/#/join" className="btn btn-sm btn-outline-primary">
                          <i className="bi bi-box-arrow-up-right me-1" />
                          {zh ? '前往' : 'Open'}
                        </a>
                      </td>
                    </tr>
                    <tr>
                      <td className="fw-semibold">
                        <i className="bi bi-braces text-secondary me-2" />
                        OIDC Discovery
                      </td>
                      <td className="font-mono-num small text-body-secondary">/.well-known/openid-configuration</td>
                      <td className="text-end">
                        <a href="/.well-known/openid-configuration" target="_blank" rel="noreferrer" className="btn btn-sm btn-outline-secondary">
                          <i className="bi bi-box-arrow-up-right me-1" />
                          {zh ? '查看' : 'View'}
                        </a>
                      </td>
                    </tr>
                  </tbody>
                </table>
              </div>
            </div>
          </div>
            )}
          </main>
        </>
      )}

      {/* Hub: Edit Profile Modal */}
      <BsModal
        show={modal?.type === 'editProfile'}
        title={zh ? '编辑个人资料' : 'Edit Profile'}
        icon="bi-pencil-square"
        onClose={closeModal}
      >
        <form onSubmit={submitEditProfile}>
          <div className="mb-3">
            <label className="form-label small">{zh ? '显示昵称' : 'Display Name'}</label>
            <input
              value={profName}
              onChange={(e) => setProfName(e.target.value)}
              className="form-control"
              required
            />
          </div>
          <div className="mb-3">
            <label className="form-label small">{zh ? '电子邮箱' : 'Email'}</label>
            <input
              type="email"
              value={profEmail}
              onChange={(e) => setProfEmail(e.target.value)}
              className="form-control"
              required
            />
          </div>
          {modalErr && <div className="alert alert-danger py-2 small">{modalErr}</div>}
          <div className="d-flex justify-content-end gap-2">
            <button type="button" onClick={closeModal} className="btn btn-outline-secondary">
              {zh ? '取消' : 'Cancel'}
            </button>
            <button type="submit" disabled={modalBusy} className="btn btn-primary">
              {modalBusy ? (zh ? '保存中...' : 'Saving...') : zh ? '保存资料' : 'Save Profile'}
            </button>
          </div>
        </form>
      </BsModal>

      {/* Hub: Change Password Modal */}
      <BsModal
        show={modal?.type === 'changePassword'}
        title={zh ? '修改登录密码' : 'Change Password'}
        icon="bi-key"
        onClose={closeModal}
      >
        <form onSubmit={submitChangePassword}>
          <div className="mb-3">
            <label className="form-label small">{zh ? '当前密码' : 'Current Password'}</label>
            <input
              type="password"
              value={oldPw}
              onChange={(e) => setOldPw(e.target.value)}
              className="form-control"
              required
            />
          </div>
          <div className="mb-3">
            <label className="form-label small">{zh ? '新密码（至少 6 位）' : 'New Password (min 6 chars)'}</label>
            <input
              type="password"
              value={newPw}
              onChange={(e) => setNewPw(e.target.value)}
              className="form-control"
              required
            />
          </div>
          {modalErr && <div className="alert alert-danger py-2 small">{modalErr}</div>}
          <div className="d-flex justify-content-end gap-2">
            <button type="button" onClick={closeModal} className="btn btn-outline-secondary">
              {zh ? '取消' : 'Cancel'}
            </button>
            <button type="submit" disabled={modalBusy} className="btn btn-primary">
              {modalBusy ? (zh ? '更新中...' : 'Updating...') : zh ? '更新密码' : 'Update Password'}
            </button>
          </div>
        </form>
      </BsModal>

      {/* Admin: Edit Global Settings Modal */}
      <BsModal
        show={modal?.type === 'editSettings'}
        title={zh ? '修改全局配置' : 'Edit Global Settings'}
        icon="bi-sliders"
        onClose={closeModal}
      >
        <form onSubmit={submitEditSettings}>
          <div className="mb-3">
            <label className="form-label small">{zh ? '站点标题' : 'Site Title'}</label>
            <input
              value={setSiteTitle}
              onChange={(e) => setSetSiteTitle(e.target.value)}
              className="form-control"
              required
            />
          </div>
          <div className="mb-3">
            <label className="form-label small">{zh ? '站点副标题' : 'Site Subtitle'}</label>
            <input
              value={setSiteSubtitle}
              onChange={(e) => setSetSiteSubtitle(e.target.value)}
              className="form-control"
              required
            />
          </div>
          <div className="mb-3">
            <label className="form-label small">{zh ? '注册策略' : 'Registration Mode'}</label>
            <select
              value={setRegMode}
              onChange={(e) => setSetRegMode(e.target.value as RegistrationMode)}
              className="form-select"
            >
              <option value="open">{zh ? '开放注册 (anyone)' : 'Open'}</option>
              <option value="invite">{zh ? '邀请码注册 (推荐)' : 'Invite Only'}</option>
              <option value="closed">{zh ? '关闭注册' : 'Closed'}</option>
            </select>
          </div>
          <div className="form-check form-switch mb-3">
            <input
              id="switchEmailVerify"
              type="checkbox"
              role="switch"
              checked={setReqEmailVerify}
              onChange={(e) => setSetReqEmailVerify(e.target.checked)}
              className="form-check-input"
            />
            <label htmlFor="switchEmailVerify" className="form-check-label small">
              {zh ? '注册时强制邮箱验证码校验' : 'Require email verification code on registration'}
            </label>
          </div>
          {modalErr && <div className="alert alert-danger py-2 small">{modalErr}</div>}
          <div className="d-flex justify-content-end gap-2">
            <button type="button" onClick={closeModal} className="btn btn-outline-secondary">
              {zh ? '取消' : 'Cancel'}
            </button>
            <button type="submit" disabled={modalBusy} className="btn btn-primary">
              {modalBusy ? (zh ? '保存中...' : 'Saving...') : zh ? '保存配置' : 'Save Settings'}
            </button>
          </div>
        </form>
      </BsModal>

      {/* Admin: Send Test Email Modal */}
      <BsModal
        show={modal?.type === 'testEmail'}
        title={zh ? '发送 Resend 测试邮件' : 'Send Resend Test Email'}
        icon="bi-send"
        onClose={closeModal}
      >
        <form onSubmit={submitTestEmail}>
          <div className="mb-3">
            <label className="form-label small">{zh ? '收件电子邮箱' : 'Recipient Email'}</label>
            <input
              type="email"
              value={testEmailTo}
              onChange={(e) => setTestEmailTo(e.target.value)}
              placeholder="hi@1x2y.uk"
              className="form-control font-mono-num"
              required
            />
          </div>
          {modalErr && <div className="alert alert-danger py-2 small">{modalErr}</div>}
          <div className="d-flex justify-content-end gap-2">
            <button type="button" onClick={closeModal} className="btn btn-outline-secondary">
              {zh ? '取消' : 'Cancel'}
            </button>
            <button type="submit" disabled={modalBusy} className="btn btn-success">
              <i className="bi bi-send me-1" />
              {modalBusy ? (zh ? '发送中...' : 'Sending...') : zh ? '发送测试邮件' : 'Send Test'}
            </button>
          </div>
        </form>
      </BsModal>

      {/* Admin: Edit User Modal */}
      <BsModal
        show={modal?.type === 'editUser'}
        title={zh ? '编辑用户权限与状态' : 'Edit User'}
        icon="bi-person-gear"
        onClose={closeModal}
      >
        {modal?.type === 'editUser' && (
          <form onSubmit={submitEditUser}>
            <div className="mb-3 p-2 rounded border bg-body-tertiary font-mono-num small">
              <div>@{modal.target.username}</div>
              <div className="text-body-secondary">{modal.target.email}</div>
            </div>
            <div className="mb-3">
              <label className="form-label small">{zh ? '角色' : 'Role'}</label>
              <select
                value={editUserRole}
                onChange={(e) => setEditUserRole(e.target.value as 'admin' | 'user')}
                className="form-select"
              >
                <option value="user">user</option>
                <option value="admin">admin</option>
              </select>
            </div>
            <div className="mb-3">
              <label className="form-label small">{zh ? '账号状态' : 'Status'}</label>
              <select
                value={editUserStatus}
                onChange={(e) => setEditUserStatus(e.target.value as 'active' | 'disabled')}
                className="form-select"
              >
                <option value="active">active</option>
                <option value="disabled">disabled</option>
              </select>
            </div>
            {modalErr && <div className="alert alert-danger py-2 small">{modalErr}</div>}
            <div className="d-flex justify-content-end gap-2">
              <button type="button" onClick={closeModal} className="btn btn-outline-secondary">
                {zh ? '取消' : 'Cancel'}
              </button>
              <button type="submit" disabled={modalBusy} className="btn btn-primary">
                {modalBusy ? (zh ? '保存中...' : 'Saving...') : zh ? '保存修改' : 'Save User'}
              </button>
            </div>
          </form>
        )}
      </BsModal>

      {/* Admin: Create Invite Modal */}
      <BsModal
        show={modal?.type === 'createInvite'}
        title={zh ? '新增邀请码' : 'Create Invite Code'}
        icon="bi-ticket-perforated"
        onClose={closeModal}
      >
        <form onSubmit={submitCreateInvite}>
          <div className="mb-3">
            <label className="form-label small">{zh ? '备注（可选）' : 'Note (optional)'}</label>
            <input
              value={inviteNote}
              onChange={(e) => setInviteNote(e.target.value)}
              placeholder={zh ? '如：发给朋友' : 'e.g. For friend'}
              className="form-control"
            />
          </div>
          <div className="row g-2 mb-3">
            <div className="col-6">
              <label className="form-label small">{zh ? '可用次数' : 'Max Uses'}</label>
              <input
                type="number"
                min={1}
                value={inviteUses}
                onChange={(e) => setInviteUses(Number(e.target.value) || 1)}
                className="form-control font-mono-num"
                required
              />
            </div>
            <div className="col-6">
              <label className="form-label small">{zh ? '有效小时（0=永久）' : 'Expires Hours (0=never)'}</label>
              <input
                type="number"
                min={0}
                value={inviteHours}
                onChange={(e) => setInviteHours(Number(e.target.value) || 0)}
                className="form-control font-mono-num"
                required
              />
            </div>
          </div>
          {modalErr && <div className="alert alert-danger py-2 small">{modalErr}</div>}
          <div className="d-flex justify-content-end gap-2">
            <button type="button" onClick={closeModal} className="btn btn-outline-secondary">
              {zh ? '取消' : 'Cancel'}
            </button>
            <button type="submit" disabled={modalBusy} className="btn btn-primary">
              <i className="bi bi-plus-lg me-1" />
              {modalBusy ? (zh ? '生成中...' : 'Creating...') : zh ? '生成邀请码' : 'Create Invite'}
            </button>
          </div>
        </form>
      </BsModal>

      {/* Admin: Create OAuth Client Modal */}
      <BsModal
        show={modal?.type === 'createClient'}
        title={zh ? '新增 OAuth2 / OIDC 应用' : 'Add OAuth Client'}
        icon="bi-app-indicator"
        onClose={closeModal}
      >
        <form onSubmit={submitCreateClient}>
          <div className="mb-3">
            <label className="form-label small">{zh ? '应用名称' : 'Application Name'}</label>
            <input
              value={clientName}
              onChange={(e) => setClientName(e.target.value)}
              placeholder={zh ? '如：VPS Pulse' : 'e.g. My App'}
              className="form-control"
              required
            />
          </div>
          <div className="mb-3">
            <label className="form-label small">{zh ? '回调 URL' : 'Redirect URIs'}</label>
            <input
              value={clientRedirect}
              onChange={(e) => setClientRedirect(e.target.value)}
              placeholder="https://app.1x2y.uk/callback"
              className="form-control font-mono-num"
              required
            />
          </div>
          {modalErr && <div className="alert alert-danger py-2 small">{modalErr}</div>}
          <div className="d-flex justify-content-end gap-2">
            <button type="button" onClick={closeModal} className="btn btn-outline-secondary">
              {zh ? '取消' : 'Cancel'}
            </button>
            <button type="submit" disabled={modalBusy} className="btn btn-primary">
              <i className="bi bi-plus-lg me-1" />
              {modalBusy ? (zh ? '添加中...' : 'Creating...') : zh ? '添加应用' : 'Add Client'}
            </button>
          </div>
        </form>
      </BsModal>

      {/* Admin: Confirm Delete Modal */}
      <BsModal
        show={modal?.type === 'confirmDelete'}
        title={zh ? '确认删除' : 'Confirm Delete'}
        icon="bi-exclamation-triangle"
        size="sm"
        onClose={closeModal}
      >
        {modal?.type === 'confirmDelete' && (
          <div>
            <p className="small mb-3">
              {zh ? '确定要删除 ' : 'Delete '}
              <strong className="font-mono-num">{modal.label}</strong>
              {zh ? ' 吗？此操作不可恢复。' : '? This action cannot be undone.'}
            </p>
            {modalErr && <div className="alert alert-danger py-2 small">{modalErr}</div>}
            <div className="d-flex justify-content-end gap-2">
              <button type="button" onClick={closeModal} className="btn btn-outline-secondary">
                {zh ? '取消' : 'Cancel'}
              </button>
              <button type="button" disabled={modalBusy} onClick={submitConfirmDelete} className="btn btn-danger">
                <i className="bi bi-trash me-1" />
                {modalBusy ? (zh ? '删除中...' : 'Deleting...') : zh ? '确认删除' : 'Delete'}
              </button>
            </div>
          </div>
        )}
      </BsModal>
    </div>
  );
}

export default App;
