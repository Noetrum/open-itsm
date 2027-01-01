import { createElement, Fragment, type ReactNode } from "react";
import type { es } from "./es";
import { localeFor, type Language } from "./languages";

/** English text that's translated. The Spanish file decides which there are; the other languages must have the same. */
type Message = keyof typeof es.messages;
type Plural = keyof typeof es.plurals;

export interface Forms {
  one: string;
  other: string;
}
export interface Translation {
  messages: Readonly<Record<Message, string>>;
  /** By the English text for more than one. */
  plurals: Readonly<Record<Plural, Forms>>;
  /** Names the product ships with that administrators can change, such as statuses. */
  shipped: Readonly<Record<keyof typeof es.shipped, string>>;
}

/** The names in `{braces}` in a text. */
type Names<S extends string> = S extends `${string}{${infer N}}${infer Rest}` ? N | Names<Rest> : never;
type Values<S extends string, V, Given extends string = never> = [Exclude<Names<S>, Given>] extends [never] ? [] : [values: Readonly<Record<Exclude<Names<S>, Given>, V>>];

let current: Language = "en";
let translation: Translation | undefined;
let rules = new Intl.PluralRules("en");

const loaders: Record<Exclude<Language, "en">, () => Promise<Translation>> = {
  es: () => import("./es").then((m) => m.es),
  de: () => import("./de").then((m) => m.de),
  fr: () => import("./fr").then((m) => m.fr),
};

/**
 * Sets the language for as long as the page is loaded. main.tsx does this before it loads the rest of the app, so text
 * and formats made once, when a module loads, are in the right language too.
 */
export async function loadLanguage(language: Language): Promise<void> {
  translation = language === "en" ? undefined : await loaders[language]();
  current = language;
  rules = new Intl.PluralRules(language);
  document.documentElement.lang = language;
}

export const language = () => current;

/** For Intl and toLocaleString. */
export const locale = () => localeFor(current);

const find = (texts: Readonly<Record<string, string>> | undefined, key: string) => (texts && Object.hasOwn(texts, key) ? texts[key] : undefined);

/** English without what tells two uses of a word apart: "Change|verb" is shown as "Change". */
const english = (key: string) => key.split("|")[0] ?? key;

const placeholder = /\{(\w+)\}/;

const fill = (text: string, values: Readonly<Record<string, string | number>> = {}) => text.split(placeholder).map((part, i) => (i % 2 === 1 ? String(values[part]) : part)).join("");

/** Text in the chosen language. Written as the English text, with `{name}` for what's filled in and `|hint` to tell two uses of a word apart. */
export function t<K extends Message>(key: K, ...[values]: Values<K, string | number>): string {
  return fill(find(translation?.messages, key) ?? english(key), values);
}

/** Text with elements in it, such as a link or a time. */
export function rich<K extends Message>(key: K, ...[values]: Values<K, ReactNode>): ReactNode {
  const parts = (find(translation?.messages, key) ?? english(key)).split(placeholder);
  const filled: Readonly<Record<string, ReactNode>> = values ?? {};
  return parts.map((part, i) => createElement(Fragment, { key: i }, i % 2 === 1 ? filled[part] : part));
}

/** Text that depends on how many there are, which `{count}` shows: `plural(n, "{count} file", "{count} files")`. Anything else in it is filled in from `values`. */
export function plural<K extends Plural>(count: number, one: string, other: K, ...[values]: Values<K, string | number, "count">): string {
  const forms = translation && Object.hasOwn(translation.plurals, other) ? translation.plurals[other] : { one, other };
  // Spanish and French also have a form for millions, which reads the same as "other" in these texts.
  return fill(rules.select(count) === "one" ? forms.one : forms.other, { ...values, count: count.toLocaleString(locale()) });
}

/** A label as it reads inside a sentence: German keeps its nouns' capitals. */
export const midSentence = (text: string) => (current === "de" ? text : text.toLocaleLowerCase(current));

/** A name from the configuration, such as a status: translated while it's the one the product ships with, and otherwise as the administrator wrote it. */
export const shipped = (name: string) => find(translation?.shipped, name) ?? name;

/** Text that reaches here as a plain string, such as what a mutation says when it worked. English when there's no translation. */
export const known = (text: string) => find(translation?.messages, text) ?? text;
