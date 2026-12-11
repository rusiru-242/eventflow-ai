// Applies the saved theme before the app renders (no flash of the wrong theme). Loaded as a file, not inline,
// so the Content Security Policy can keep script-src 'self'. Mirrors src/lib/theme.ts.
;(function () {
  try {
    var stored = localStorage.getItem('eventflow.theme')
    var dark =
      stored === 'dark' ||
      (stored !== 'light' && window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches)
    document.documentElement.classList.toggle('dark', dark)
  } catch (e) {
    // Storage unavailable: the light theme applies until the app starts.
  }
})()
