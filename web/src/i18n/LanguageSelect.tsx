import { useEffect, useRef, useState } from "react";
import { useNotificationPreferences, useSetNotificationLanguage } from "@/api/queries";
import { Select } from "@/components/ui/input";
import { language, t } from "./i18n";
import { languages, preferredLanguage, readLanguage, saveLanguage, type Language } from "./languages";

/**
 * Picks the app's language, or follows the browser's. Remembered in this browser; loads the app again to use it. The server is told
 * first, so a choice never leaves notifications and emails in another language than the app.
 */
export function LanguageSelect() {
  const tell = useSetNotificationLanguage();
  const [chosen, setChosen] = useState(readLanguage);
  const choose = (next: Language | undefined) => {
    tell.mutate(next ?? preferredLanguage(), {
      onSuccess: () => {
        if (!saveLanguage(next)) return;
        setChosen(next);
        window.location.reload();
      },
    });
  };
  return (
    <div>
      <Select
        aria-label={t("Language")}
        className="h-8 w-auto py-1"
        value={chosen ?? ""}
        disabled={tell.isPending}
        onChange={(e) => choose(e.target.value === "" ? undefined : (e.target.value as Language))}
      >
        <option value="">{t("Automatic")}</option>
        {Object.entries(languages).map(([key, name]) => (
          <option key={key} value={key} lang={key}>
            {name}
          </option>
        ))}
      </Select>
      {tell.isError && (
        <p role="alert" className="mt-1 text-xs text-destructive">
          {tell.error.message}
        </p>
      )}
    </div>
  );
}

/**
 * Tells the server the app's language the first time someone opens the app, for their notifications and emails. Later only a choice
 * changes it, so another device with another browser language doesn't.
 */
export function NotificationLanguage() {
  const preferences = useNotificationPreferences();
  const { mutate } = useSetNotificationLanguage();
  const told = useRef(false);
  const unknown = preferences.data?.language === null;
  useEffect(() => {
    if (!unknown || told.current) return;
    told.current = true;
    mutate(language());
  }, [unknown, mutate]);
  return null;
}
