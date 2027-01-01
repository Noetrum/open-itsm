/** The languages the app comes in, by their own names, as people look for theirs. */
export const languages = { en: "English", es: "Español", de: "Deutsch", fr: "Français" } as const;
export type Language = keyof typeof languages;

export const languageStorageKey = "noetrum.language";

const isLanguage = (value: string | null): value is Language => value !== null && Object.hasOwn(languages, value);

/** The language someone chose in this browser; undefined to follow the browser's own. */
export function readLanguage(): Language | undefined {
  try {
    const stored = window.localStorage.getItem(languageStorageKey);
    return isLanguage(stored) ? stored : undefined;
  } catch {
    return undefined;
  }
}

/** False when it couldn't be kept, as the choice only takes effect when the app is loaded again. */
export function saveLanguage(language: Language | undefined): boolean {
  try {
    if (language === undefined) window.localStorage.removeItem(languageStorageKey);
    else window.localStorage.setItem(languageStorageKey, language);
    return true;
  } catch {
    return false;
  }
}

const baseOf = (tag: string) => tag.toLowerCase().split("-")[0] ?? "";

/** The first of the browser's languages the app comes in, or English. */
export function preferredLanguage(browser: readonly string[] = navigator.languages): Language {
  return browser.map(baseOf).find(isLanguage) ?? "en";
}

/** How to write dates and numbers in a language: as its speakers do where this browser's user is, such as de-AT, when known. */
export function localeFor(language: Language, browser: readonly string[] = navigator.languages): string {
  return browser.find((tag) => baseOf(tag) === language) ?? language;
}
