/** The person's theme for this browser. "system" follows the operating system and is stored as nothing. */
export const themes = ["system", "light", "dark"] as const;
export type Theme = (typeof themes)[number];

/** Also read by public/theme.js, before the app loads. */
export const themeStorageKey = "noetrum.theme";

function parseTheme(value: string | null): Theme {
  return value === "light" || value === "dark" ? value : "system";
}

export function readTheme(storage: Storage = window.localStorage): Theme {
  try {
    return parseTheme(storage.getItem(themeStorageKey));
  } catch {
    return "system";
  }
}

/** index.css reads the attribute; without one it follows the operating system. */
export function applyTheme(theme: Theme): void {
  if (theme === "system") delete document.documentElement.dataset.theme;
  else document.documentElement.dataset.theme = theme;
}

export function saveTheme(theme: Theme, storage: Storage = window.localStorage): void {
  applyTheme(theme);
  try {
    if (theme === "system") storage.removeItem(themeStorageKey);
    else storage.setItem(themeStorageKey, theme);
  } catch {
    // Storage unavailable: the choice lasts until the page is reloaded.
  }
}
