import { locale, refusalTexts, shipped, shippedInside } from "../i18n";
import { describeUse } from "@/configuration/listUses";
import { weekdayName } from "@/lib/dates";
import type { es } from "./es";

export type Refusals = Readonly<Record<keyof typeof es, string>>;

interface Template {
  pattern: RegExp;
  names: readonly string[];
  translated: string;
}

const placeholder = /\{(\w+)\}/;
const numbers = new Set(["max", "min", "count"]);
/** Names and lists of them, which don't run on into another sentence: then it's two explanations, not one. */
const withinSentence = new Set(["label", "options", "fields", "statuses", "allowed", "roles", "ticket"]);
const byRule = "{message} (set by rule '{rule}')";

/** A status or the like by its key, such as in_progress, which the server names in a list of what's possible. */
const byKey = (key: string) => shippedInside(key.replaceAll("_", " ")) ?? key;
const byKeys = (keys: string) => keys.split(", ").map(byKey).join(", ");

/** What to do with a filled-in value, by its name in the texts. The others are shown as they are. */
const values: Readonly<Record<string, (value: string, texts: Readonly<Record<string, string>>) => string>> = {
  label: shipped,
  type: shipped,
  // The server writes these in lower case, as they're inside its sentence.
  field: (value) => shippedInside(value) ?? value,
  changeType: byKey,
  status: byKey,
  other: byKey,
  statuses: byKeys,
  weekday: weekdayName,
  uses: (value) => value.split(", ").map(describeUse).join(", "),
  // What differs in a package: "label of x", or the name of a property, which stays as it is in the file.
  changes: (value, texts) => value.split(", ").map((change) => one(change, texts) ?? change).join(", "),
  // A whole explanation, such as why an action failed.
  explanation: (value, texts) => explain(value, texts) ?? value,
  state: (value, texts) => (Object.hasOwn(texts, value) ? (texts[value] ?? value) : value),
};

const escape = (text: string) => text.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");

function compile(texts: Readonly<Record<string, string>>): Template[] {
  return Object.entries(texts)
    .filter(([english]) => english !== byRule && placeholder.test(english))
    .map(([english, translated]) => {
      const parts = english.split(placeholder);
      const hole = (name: string) => {
        if (numbers.has(name)) return "(\\d+(?:[.,'’\\s]\\d{3})*)";
        return withinSentence.has(name) ? "((?:(?![.!?] ).)+?)" : "(.+?)";
      };
      return {
        pattern: new RegExp(`^${parts.map((part, i) => (i % 2 === 1 ? hole(part) : escape(part))).join("")}$`, "s"),
        names: parts.filter((_, i) => i % 2 === 1),
        translated,
        literal: parts.filter((_, i) => i % 2 === 0).join("").length,
      };
    })
    // The text with the most words of its own says best what was meant.
    .sort((a, b) => b.literal - a.literal);
}

let compiled: { texts: Readonly<Record<string, string>>; templates: Template[] } | undefined;

function templatesOf(texts: Readonly<Record<string, string>>): Template[] {
  if (compiled?.texts !== texts) compiled = { texts, templates: compile(texts) };
  return compiled.templates;
}

const fill = (text: string, filled: Readonly<Record<string, string>>) => text.split(placeholder).map((part, i) => (i % 2 === 1 ? (filled[part] ?? "") : part)).join("");

function one(text: string, texts: Readonly<Record<string, string>>): string | undefined {
  if (Object.hasOwn(texts, text)) return texts[text];
  for (const { pattern, names, translated } of templatesOf(texts)) {
    const match = pattern.exec(text);
    if (!match) continue;
    const filled = names.map((name, i) => {
      const value = match[i + 1] ?? "";
      if (numbers.has(name)) return [name, Number(value.replace(/\D/g, "")).toLocaleString(locale())];
      return [name, values[name]?.(value, texts) ?? value];
    });
    return fill(translated, Object.fromEntries(filled) as Record<string, string>);
  }
  return undefined;
}

/** Several sentences that were each a text of their own, the longest known first, as some texts have more than one sentence. */
function sentences(text: string, texts: Readonly<Record<string, string>>): string | undefined {
  const whole = one(text, texts);
  if (whole !== undefined) return whole;
  for (const end of [...text.matchAll(/[.!?)] /g)].map((m) => m.index + 1).reverse()) {
    const first = withRule(text.slice(0, end), texts) ?? one(text.slice(0, end), texts);
    const rest = first === undefined ? undefined : (withRule(text.slice(end + 1), texts) ?? sentences(text.slice(end + 1), texts));
    if (first !== undefined && rest !== undefined) return `${first} ${rest}`;
  }
  return undefined;
}

/** An error about a value that a rule filled in says which rule. The error itself may be an administrator's own text. */
function withRule(text: string, texts: Readonly<Record<string, string>>): string | undefined {
  const match = /^((?:(?! \(set by rule ').)+) \(set by rule '([^']+)'\)$/s.exec(text);
  const translated = texts[byRule];
  if (!match || translated === undefined) return undefined;
  const [, message = "", rule = ""] = match;
  return fill(translated, { message: sentences(message, texts) ?? message, rule });
}

const explain = (text: string, texts: Readonly<Record<string, string>>) => withRule(text, texts) ?? sentences(text, texts);

/**
 * Why the server refused something, in the chosen language. The server always answers in English, which integrations and its logs
 * rely on, so its texts are recognised here. One that isn't known, such as an administrator's own rule message, stays as it is.
 */
export function refusal(text: string): string {
  const texts = refusalTexts();
  // Nothing the server explains is this long; don't search someone's whole document for a match.
  if (texts === undefined || text.length > 4000) return text;
  // "path: what's wrong with it"
  const [, path = "", rest = ""] = /^([a-z][\w.[\]]*: )(.+)$/s.exec(text) ?? [];
  const inner = rest && explain(rest, texts);
  return inner ? path + inner : (explain(text, texts) ?? text);
}
