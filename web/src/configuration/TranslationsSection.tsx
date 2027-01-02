import { Languages } from "lucide-react";
import { useId, useState } from "react";
import { Input, Select, Textarea } from "@/components/ui/input";
import { FormRow } from "@/forms/FormRow";
import { FormSection } from "@/forms/FormSection";
import { language, t } from "@/i18n/i18n";
import { languages, type Language } from "@/i18n/languages";
import { languageKeys, type Texts } from "./translations";

export interface TranslatableText {
  /** Tells the texts apart while editing. */
  id: string | number;
  /** What the text is, such as "Help text", or the value it's for. */
  label: string;
  /** The text to translate, when `label` doesn't already say it. */
  original?: string;
  maxLength: number;
  multiline?: boolean;
  texts: Texts;
  onChange: (texts: Texts) => void;
}

interface Props {
  /** Those with something to translate. */
  texts: readonly TranslatableText[];
  /** The form's messages by the server's paths; the ones about translations show here. */
  messages: Readonly<Record<string, string>>;
}

const countIn = (texts: readonly TranslatableText[], l: Language) => texts.filter((text) => text.texts[l]?.trim()).length;

/** Opens on a language someone already translated into, or else on one the administrator isn't writing in. */
const firstLanguage = (texts: readonly TranslatableText[]): Language =>
  languageKeys.find((l) => countIn(texts, l) > 0) ?? languageKeys.find((l) => l !== "en" && l !== language()) ?? "en";

/** Writes what people see in each language instead of the texts above it, one language at a time. */
export function TranslationsSection({ texts, messages }: Props) {
  const id = useId();
  const [chosen, setChosen] = useState<Language>(() => firstLanguage(texts));
  const problems = [...new Set(Object.entries(messages).flatMap(([path, message]) => (/(^|\.)translations(\.|$)/.test(path) ? [message] : [])))];

  return (
    <FormSection title={t("Translations")} icon={Languages} description={t("What people see who use Noetrum in another language. Where you leave a translation empty, they see Noetrum's own translation if it has one, and otherwise the text as written above.")}>
      <FormRow id={`${id}-language`} label={t("Language")}>
        <Select id={`${id}-language`} className="sm:w-72" value={chosen} onChange={(e) => setChosen(e.target.value as Language)}>
          {languageKeys.map((l) => (
            <option key={l} value={l}>
              {t("{language} ({done} of {total})", { language: languages[l], done: countIn(texts, l), total: texts.length })}
            </option>
          ))}
        </Select>
      </FormRow>
      {texts.length === 0 && <p className="text-sm text-muted-foreground">{t("Enter a label first.")}</p>}
      <div className="grid items-start gap-4 sm:grid-cols-2">
        {texts.map((text) => {
          const at = `${id}-${text.id}`;
          const Box = text.multiline ? Textarea : Input;
          return (
            <div key={text.id} className={text.multiline ? "sm:col-span-2" : undefined}>
              <FormRow id={at} label={text.label} hint={text.original}>
                <Box
                  id={at}
                  // For the spelling checker and screen readers.
                  lang={chosen}
                  maxLength={text.maxLength}
                  value={text.texts[chosen] ?? ""}
                  onChange={(e) => text.onChange({ ...text.texts, [chosen]: e.target.value })}
                />
              </FormRow>
            </div>
          );
        })}
      </div>
      {problems.length > 0 && (
        <p role="alert" className="text-sm text-destructive">
          {problems.join(" ")}
        </p>
      )}
    </FormSection>
  );
}
