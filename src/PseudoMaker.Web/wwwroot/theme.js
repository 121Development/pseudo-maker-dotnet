'use strict';

// Light/dark theme. Loaded in <head> so the page never flashes in the wrong theme. Follows the
// device until the person picks one; only that choice ("light" or "dark") is stored, in the browser.
(() => {
  const KEY = 'theme';
  const device = window.matchMedia('(prefers-color-scheme: dark)');
  const stored = () => {
    try {
      const v = localStorage.getItem(KEY);
      return v === 'light' || v === 'dark' ? v : null;
    } catch (_) { return null; }
  };
  const current = () => (document.documentElement.classList.contains('dark') ? 'dark' : 'light');

  function apply(theme) {
    document.documentElement.classList.toggle('dark', theme === 'dark');
    const btn = document.getElementById('theme-toggle');
    if (!btn) return;
    const label = `Switch to ${theme === 'dark' ? 'light' : 'dark'} theme`;
    btn.setAttribute('aria-label', label);
    btn.title = label;
  }
  const refresh = () => apply(stored() || (device.matches ? 'dark' : 'light'));

  refresh();
  device.addEventListener('change', refresh);
  window.addEventListener('storage', (ev) => { if (ev.key === KEY) refresh(); }); // other open tabs
  document.addEventListener('DOMContentLoaded', () => {
    refresh();
    document.getElementById('theme-toggle').addEventListener('click', () => {
      const next = current() === 'dark' ? 'light' : 'dark';
      try { localStorage.setItem(KEY, next); } catch (_) { /* applies to this page only */ }
      apply(next);
    });
  });
})();
