// Applies the chosen theme before the first paint, so the page doesn't flash the other one. A separate file because
// the content security policy allows no inline scripts. The key and values match src/theme/theme.ts.
try {
  const theme = localStorage.getItem("noetrum.theme");
  if (theme === "light" || theme === "dark") document.documentElement.dataset.theme = theme;
} catch {
  // Storage unavailable: follow the operating system.
}
