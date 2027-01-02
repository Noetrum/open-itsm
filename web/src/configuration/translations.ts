import type { ResolvedType } from "@/api/client";
import type { ValueList } from "@/api/configuration";
import { language } from "@/i18n/i18n";
import { languages, type Language } from "@/i18n/languages";

/** One text as administrators translated it, by language. */
export type Texts = Readonly<Partial<Record<Language, string>>>;

/** A field's texts as its form edits them. Options are by what the option says, and may include ones that were taken out again. */
export interface FieldTexts {
  label: Texts;
  description: Texts;
  options: Readonly<Record<string, Texts>>;
}

export const noTexts: FieldTexts = { label: {}, description: {}, options: {} };

export const languageKeys = Object.keys(languages) as Language[];

type Translations = NonNullable<ResolvedType["fields"][number]["translations"]>;

const filled = (texts: Texts): [Language, string][] =>
  languageKeys.flatMap((l): [Language, string][] => {
    const text = texts[l]?.trim();
    return text ? [[l, text]] : [];
  });

/** What to send for a list's value. Empty when there's nothing, which removes what was there. */
export const toTranslations = (texts: Texts): Record<string, string> => Object.fromEntries(filled(texts));

/** What to send for a field: its texts by language, without options it doesn't have. */
export function toFieldTranslations(texts: FieldTexts, options: readonly string[]): Translations {
  const result: Translations = {};
  const at = (l: Language) => (result[l] ??= {});
  for (const [l, text] of filled(texts.label)) at(l).label = text;
  for (const [l, text] of filled(texts.description)) at(l).description = text;
  for (const option of options) {
    for (const [l, text] of filled(textsOf(texts.options, option))) (at(l).options ??= {})[option] = text;
  }
  return result;
}

/** An option can be called anything, "constructor" too. */
export const textsOf = (options: FieldTexts["options"], option: string): Texts => (Object.hasOwn(options, option) ? options[option] : undefined) ?? {};

export function toFieldTexts(translations: Translations | null | undefined): FieldTexts {
  const label: Partial<Record<Language, string>> = {};
  const description: Partial<Record<Language, string>> = {};
  const options = new Map<string, Partial<Record<Language, string>>>();
  for (const l of languageKeys) {
    const texts = translations?.[l];
    if (texts?.label) label[l] = texts.label;
    if (texts?.description) description[l] = texts.description;
    for (const [option, text] of Object.entries(texts?.options ?? {})) options.set(option, { ...options.get(option), [l]: text });
  }
  return { label, description, options: Object.fromEntries(options) };
}

interface Labelled {
  label: string;
  translations?: Readonly<Record<string, string>> | null;
}

const inMyLanguage = <T extends Labelled>(value: T): T => ({ ...value, label: value.translations?.[language()] ?? value.label });

/**
 * A type with the labels, help texts and choices administrators translated in the app's language, and the rest as written. Done where
 * a type is loaded, so every form, list and timeline has them. What's edited is loaded apart, as written.
 */
export function localizeType(type: ResolvedType): ResolvedType {
  return {
    ...type,
    fields: type.fields.map((f) => {
      const texts = f.translations?.[language()];
      return { ...f, label: texts?.label ?? f.label, description: texts?.description ?? f.description, choices: f.choices.map(inMyLanguage) };
    }),
    coreFields: type.coreFields.map((f) => ({ ...f, choices: f.choices.map(inMyLanguage) })),
  };
}

/** A list with its values' labels in the app's language, where administrators translated them. */
export const localizeList = (list: ValueList): ValueList => ({ ...list, values: list.values.map(inMyLanguage) });
