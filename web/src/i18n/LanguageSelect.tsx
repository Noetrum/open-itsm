import { Select } from "@/components/ui/input";
import { t } from "./i18n";
import { languages, readLanguage, saveLanguage, type Language } from "./languages";

/** Picks the app's language, or follows the browser's. Remembered in this browser; loads the app again to use it. */
export function LanguageSelect() {
  return (
    <Select
      aria-label={t("Language")}
      className="h-8 w-auto py-1"
      defaultValue={readLanguage() ?? ""}
      onChange={(e) => {
        if (saveLanguage(e.target.value === "" ? undefined : (e.target.value as Language))) window.location.reload();
      }}
    >
      <option value="">{t("Automatic")}</option>
      {Object.entries(languages).map(([key, name]) => (
        <option key={key} value={key} lang={key}>
          {name}
        </option>
      ))}
    </Select>
  );
}
