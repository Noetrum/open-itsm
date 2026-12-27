import { readFileSync } from "node:fs";
import { act, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it } from "vitest";
import { ThemeSelect } from "./ThemeSelect";
import { readTheme, themeStorageKey } from "./theme";

const root = document.documentElement;

/** What index.html runs before the app loads. */
const runBootScript = () => void new Function(readFileSync("public/theme.js", "utf8"))();

afterEach(() => {
  localStorage.clear();
  delete root.dataset.theme;
});

describe("ThemeSelect", () => {
  it("follows the operating system until a theme is chosen, and can go back", async () => {
    render(<ThemeSelect />);
    const select = screen.getByRole("combobox", { name: "Theme" });
    expect(select).toHaveValue("system");
    expect(root.dataset.theme).toBeUndefined();

    await userEvent.selectOptions(select, "dark");
    expect(root.dataset.theme).toBe("dark");
    expect(readTheme()).toBe("dark");

    await userEvent.selectOptions(select, "system");
    expect(root.dataset.theme).toBeUndefined();
    expect(localStorage.getItem(themeStorageKey)).toBeNull();
  });

  it("takes over a theme chosen in another tab", () => {
    render(<ThemeSelect />);
    localStorage.setItem(themeStorageKey, "light");
    act(() => void window.dispatchEvent(new StorageEvent("storage", { key: themeStorageKey })));
    expect(root.dataset.theme).toBe("light");
    expect(screen.getByRole("combobox", { name: "Theme" })).toHaveValue("light");
  });
});

describe("theme.js", () => {
  it("applies the stored theme before the app starts", () => {
    localStorage.setItem(themeStorageKey, "dark");
    runBootScript();
    expect(root.dataset.theme).toBe("dark");
  });

  it("ignores anything but a known theme", () => {
    localStorage.setItem(themeStorageKey, "<script>");
    runBootScript();
    expect(root.dataset.theme).toBeUndefined();
    expect(readTheme()).toBe("system");
  });
});
