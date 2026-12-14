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
  getHref: function () {
    return window.location.href;
  },
  getOrigin: function () {
    return window.location.origin;
  },
  redirect: function (url) {
    window.location.href = url;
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
  requestJson: async function (method, url, payload) {
    const opts = {
      method: method || 'GET',
      credentials: 'same-origin',
      headers: {}
    };
    if (payload !== undefined && payload !== null && method !== 'GET' && method !== 'HEAD') {
      opts.headers['Content-Type'] = 'application/json';
      opts.body = JSON.stringify(payload);
    }
    const res = await fetch(url, opts);
    let data = null;
    try {
      data = await res.json();
    } catch (_) {
      data = null;
    }
    return { ok: res.ok, status: res.status, data: data };
  }
};
