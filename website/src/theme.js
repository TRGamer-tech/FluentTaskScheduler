// Runs before the page is drawn, so that a chosen theme does not flash.
(() => {
  const root = document.documentElement;
  try {
    const theme = localStorage.getItem('theme');
    if (theme === 'light' || theme === 'dark') root.dataset.theme = theme;
    if (localStorage.getItem('oled') === 'on') root.dataset.oled = '';
  } catch {
    // Storage is blocked: the page follows the system.
  }
})();
