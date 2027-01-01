import { useEffect, useState } from "react";
import { Select } from "@/components/ui/input";
import { applyTheme, readTheme, saveTheme, themes, themeStorageKey, type Theme } from "./theme";
import { t } from "@/i18n/i18n";

const labels: Record<Theme, string> = { system: t("System|theme"), light: t("Light"), dark: t("Dark") };

/** Picks the light or dark theme, or follows the operating system. Remembered in this browser. */
export function ThemeSelect() {
  const [theme, setTheme] = useState(readTheme);

  // Another tab changed it (a null key means storage was cleared).
  useEffect(() => {
    const onStorage = (e: StorageEvent) => {
      if (e.key !== themeStorageKey && e.key !== null) return;
      const next = readTheme();
      applyTheme(next);
      setTheme(next);
    };
    window.addEventListener("storage", onStorage);
    return () => window.removeEventListener("storage", onStorage);
  }, []);

  return (
    <Select
      aria-label={t("Theme")}
      className="h-8 w-auto py-1"
      value={theme}
      onChange={(e) => {
        const next = e.target.value as Theme;
        saveTheme(next);
        setTheme(next);
      }}
    >
      {themes.map((t) => (
        <option key={t} value={t}>
          {labels[t]}
        </option>
      ))}
    </Select>
  );
}
