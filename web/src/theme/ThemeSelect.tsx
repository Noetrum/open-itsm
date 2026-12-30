import { useEffect, useState } from "react";
import { Select } from "@/components/ui/input";
import { applyTheme, readTheme, saveTheme, themes, themeStorageKey, type Theme } from "./theme";

const labels: Record<Theme, string> = { system: "System", light: "Light", dark: "Dark" };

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
      aria-label="Theme"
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
