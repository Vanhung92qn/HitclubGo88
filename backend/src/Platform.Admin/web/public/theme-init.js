// Served same-origin from /theme-init.js and run synchronously before the app's module script, so the theme is set
// before first paint and there is no flash of the wrong one. The admin default is light. localStorage holds only the
// viewer's theme preference (no token). Loaded this way, not inline, because the admin CSP is script-src 'self'.
try {
  var t = localStorage.getItem('admin-theme') || 'light'
  if (t !== 'system') document.documentElement.setAttribute('data-theme', t)
} catch (e) {
  document.documentElement.setAttribute('data-theme', 'light')
}
