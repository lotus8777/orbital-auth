window.orbitalAuth = {
  getTheme: function () {
    return localStorage.getItem('orbital_auth_amd_theme') !== 'light';
  },
  setTheme: function (dark) {
    document.documentElement.setAttribute('data-bs-theme', dark ? 'dark' : 'light');
    localStorage.setItem('orbital_auth_amd_theme', dark ? 'dark' : 'light');
  },
  getLang: function () {
    return localStorage.getItem('orbital_auth_lang') === 'en' ? 'en' : 'zh';
  },
  setLang: function (lang) {
    localStorage.setItem('orbital_auth_lang', lang);
  },
  setTitle: function (title) {
    document.title = title;
  },
  getHash: function () {
    return window.location.hash || '#/';
  },
  setHash: function (hash) {
    window.location.hash = hash;
  },
  getHref: function () {
    return window.location.href;
  },
  getOrigin: function () {
    return window.location.origin;
  },
  redirect: function (url) {
    window.location.href = url;
  },
  reloadToHash: function (hash) {
    window.location.hash = hash || '#/';
    window.location.reload();
  },
  copyText: function (text) {
    if (navigator.clipboard && navigator.clipboard.writeText) {
      return navigator.clipboard.writeText(text);
    }
    return Promise.resolve();
  },
  setModalOpen: function (open) {
    document.body.classList.toggle('modal-open', !!open);
  },
  watchHash: function (dotNetRef) {
    const handler = () => {
      dotNetRef.invokeMethodAsync('OnHashChanged', window.location.hash || '#/');
    };
    window.addEventListener('hashchange', handler);
    return {
      dispose: function () {
        window.removeEventListener('hashchange', handler);
      }
    };
  },
  postJson: async function (url, payload) {
    const res = await fetch(url, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(payload || {})
    });
    let data = {};
    try {
      data = await res.json();
    } catch (_) {
      data = {};
    }
    return { ok: res.ok, status: res.status, data: data };
  }
};
