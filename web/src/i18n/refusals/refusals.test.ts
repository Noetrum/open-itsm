import { globSync, readFileSync } from "node:fs";
import { basename, join } from "node:path";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { loadLanguage } from "../i18n";
import { hole, textsIn } from "./csharpText";
import { de } from "./de";
import { es } from "./es";
import { fr } from "./fr";
import { refusal } from "./refusals";
import { administrators, clients, composed, covered, fromAspNet, introductions, notCovered, words } from "./serverTexts";

const root = join(process.cwd(), "..");
const keys = Object.keys(es);

/** With every filled-in value as a hole; values next to each other are one. */
const holes = (text: string) => text.replace(/\{\w*\}/g, hole).replace(/(\{\}){2,}/g, hole);
const known = new Set(keys.map(holes));

const files = globSync(["src/Modules/*/{Api,Application,Domain,Rules,Validation}/**/*.cs", "src/Noetrum.Host/**/*.cs", "src/Noetrum.Api.Conventions/**/*.cs", "src/Noetrum.Expressions/**/*.cs", "src/Modules/Noetrum.Modules.People.Contracts/*.cs"], { cwd: root })
  .map((f) => f.replaceAll("\\", "/"))
  .filter((f) => !/\/(bin|obj|Words)\//.test(f))
  .sort();

const forDevelopers = /(Message = |(InvalidOperation|Argument|Cryptographic|NotSupported|HttpRequest|Unreachable)Exception\(\s*|Description\(\s*|Summary\(\s*|\.Validate\([^"]*)$/;

/** What reads as an explanation. Checks of a field's value only give the end of the sentence, "must be text", which starts with the field's label. */
const explanations = (file: string) =>
  textsIn(readFileSync(join(root, file), "utf8"))
    .filter(({ before }) => !forDevelopers.test(before))
    .map(({ text }) => (/^(must|can't be|has an?) [^.]*$/.test(text) ? `${hole} ${text}.` : text.trim()))
    .filter((text) => /\s/.test(text) && /(\.|[.}] \{\}|rule '\{\}'\))$/.test(text))
    .map(holes);

/** The longest entry that fits decides, so a file can be taken out of its folder. */
const isCovered = (file: string) => {
  const longest = (list: readonly string[]) => Math.max(-1, ...list.filter((entry) => file.includes(`/${entry}`)).map((entry) => entry.length));
  const [yes, no] = [longest(covered), longest(notCovered)];
  return yes === no ? undefined : yes > no;
};
const isIn = (list: readonly string[], file: string) => list.some((entry) => file.includes(`/${entry}`));

/** Whether a text could be what was written for `key`. */
const fits = (key: string, text: string) => new RegExp(holes(key).split(hole).map((part) => part.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")).join(".+"), "s").test(text);

afterEach(() => loadLanguage("en"));

describe("the texts of the server", () => {
  const left = new Set([...administrators, ...clients].map(holes));
  const found = new Map(files.filter(isCovered).map((f) => [f, explanations(f)]));

  it("come from files that were looked at", () => {
    const unknown = files.filter((f) => isCovered(f) === undefined && explanations(f).length > 0);
    expect(unknown, "Add them to covered or notCovered in serverTexts.ts").toEqual([]);
    expect([...covered, ...notCovered].filter((entry) => !files.some((f) => isIn([entry], f))), "These files are gone").toEqual([]);
  });

  it("are all translated, or left in English for a reason", () => {
    const missing = [...found].flatMap(([file, texts]) => texts.filter((text) => !known.has(text) && !left.has(text) && composed[text] === undefined).map((text) => `${basename(file)}: ${text}`));
    expect(missing, "Add them to es.ts, de.ts and fr.ts here, or to a list in serverTexts.ts").toEqual([]);
  });

  it("are all still there", () => {
    const all = new Set([...found.values()].flat());
    const examples = Object.entries(composed).flatMap(([text, written]) => (all.has(text) ? written : []));
    const code = new Set([...found.keys()].flatMap((f) => textsIn(readFileSync(join(root, f), "utf8")).map(({ text }) => holes(text))));
    expect(introductions.filter((text) => !code.has(text))).toEqual([]);
    const isUsed = (key: string) => all.has(holes(key)) || introductions.includes(holes(key)) || examples.some((e) => fits(key, e));
    expect(keys.filter((key) => !isUsed(key) && !fromAspNet.includes(key) && !words.includes(key))).toEqual([]);
    expect([...Object.keys(composed), ...left].filter((text) => !all.has(text)), "serverTexts.ts lists texts that are gone").toEqual([]);
  });
});

describe.each([
  ["es", es],
  ["de", de],
  ["fr", fr],
] as const)("in %s", (language, texts) => {
  beforeEach(() => loadLanguage(language));

  const sample = (name: string, i: number) => (["max", "min", "count"].includes(name) ? String(i + 3) : ["label", "options", "fields", "statuses", "allowed", "roles", "ticket"].includes(name) ? `Büro ${i} (1.5)` : `x${i} "q". z'`);

  it("fills in only what the server said", () => {
    const names = (text: string) => [...text.matchAll(/\{(\w+)\}/g)].map((m) => m[1]);
    expect(Object.entries(texts).filter(([key, text]) => names(text).some((n) => !names(key).includes(n)))).toEqual([]);
  });

  it("recognises every text as itself", () => {
    for (const [key, text] of Object.entries(texts)) {
      const seen: Record<string, string> = {};
      const value = (name: string) => (seen[name] ??= name === "rule" ? "vip" : sample(name, Object.keys(seen).length));
      const fill = (s: string) => s.replace(/\{(\w+)\}/g, (_, name: string) => value(name));
      const sent = fill(key);
      expect(refusal(sent), key).toBe(fill(text));
    }
  });

  it("knows the sentences the server puts together", () => {
    const left = Object.values(composed).flat().filter((text) => {
      const words = text.split(" ");
      const shown = refusal(text);
      // Four words in a row that are still there are a part that wasn't translated.
      return shown === text || words.some((_, i) => i + 4 <= words.length && shown.includes(words.slice(i, i + 4).join(" ")));
    });
    expect(left).toEqual([]);
  });
});

describe("a refusal", () => {
  beforeEach(() => loadLanguage("de"));

  it("is translated where an error is shown", () => {
    expect(new ApiError(404, { title: "Not Found", detail: "Work item not found." }).message).toBe("Das Ticket wurde nicht gefunden.");
    expect(new ApiError(403, { title: "Forbidden" }).message).toBe("Sie sind dazu nicht berechtigt.");
    const error = new ApiError(400, { errors: { priority: ["Priority must be between 1 and 5."] } });
    expect(fieldErrors(error)).toEqual({ priority: "Die Priorität muss zwischen 1 und 5 liegen." });
    expect(error.problem.errors).toEqual({ priority: ["Priority must be between 1 and 5."] });
  });

  it("names fields and statuses as the page does", () => {
    expect(refusal("Planned end can't be before planned start.")).toBe("Geplantes Ende darf nicht vor Geplanter Beginn liegen.");
    expect(refusal("Can't move from 'in_progress' to 'new'. Allowed: on_hold, With Vendor.")).toBe("Der Wechsel von „In Bearbeitung“ zu „Neu“ ist nicht möglich. Erlaubt sind: Zurückgestellt, With Vendor.");
  });

  it("writes numbers as the language does", () => {
    expect(refusal("Use 1 to 1,000,000, or leave it out for any number.")).toContain("1.000.000");
    expect(refusal("Description must be at most 100000 characters.")).toContain("100.000");
  });

  it("can be several at once, with where they are and the rule behind them", () => {
    expect(refusal("Root cause is required. Title is required.")).toBe("Grundursache ist erforderlich. Der Titel ist erforderlich.");
    expect(refusal("title: Title is required.")).toBe("title: Der Titel ist erforderlich.");
    expect(refusal("Title is required. (set by rule 'vip')")).toBe("Der Titel ist erforderlich. (gesetzt durch die Regel „vip“)");
    expect(refusal("Our own words. (set by rule 'vip')")).toBe("Our own words. (gesetzt durch die Regel „vip“)");
  });

  it("explains what an automation rule's run did, also when one action failed after another", () => {
    expect(refusal("Action 1 created work item 42. Action 2 failed: Work item not found.")).toBe("Aktion 1 hat das Ticket 42 erstellt. Aktion 2 ist fehlgeschlagen: Das Ticket wurde nicht gefunden.");
    expect(refusal("The condition failed: our own words")).toBe("Die Bedingung ist fehlgeschlagen: our own words");
  });

  it("names what uses a list, what differs in a package and a kind of rule in the same language", () => {
    expect(refusal("Value list 'site' is in use by field incident.site, lifecycle of incident.")).toBe("Die Werteliste „site“ wird verwendet: Feld incident.site, Lebenszyklus von incident.");
    expect(refusal("Changes: description, label of phone, new value fax.")).toBe("Änderungen: description, Bezeichnung von phone, neuer Wert fax.");
    expect(refusal("kind: Rule 'vip' is inherited as a ReadOnly rule; an override must have the same kind.")).toBe("kind: Die Regel „vip“ wird mit der Art „Schreibgeschützt“ geerbt; eine Abweichung muss von derselben Art sein.");
    expect(refusal("The lifecycle of 'incident' uses this list: The initial status 'new' is inactive.")).toBe("Der Lebenszyklus von „incident“ verwendet diese Liste: Der Anfangsstatus „Neu“ ist nicht aktiv.");
  });

  it("stays as it is when it isn't the server's own", () => {
    for (const text of ["Ask the service desk before you choose this.", "constructor", "Our own words. Title is required.", ""]) expect(refusal(text)).toBe(text);
  });
});

it("is left alone in English", () => {
  expect(refusal("Work item not found.")).toBe("Work item not found.");
});

it("reads the texts in C#", () => {
  const source = `// "not this"
    var a = $"At most {(x ? "one, or" : Name("b"))} of {{these}}.";
    var b = "Two " /* + "no" */ + c; var d = '"'; var e = "said \\"so\\""
        + $" and {n:N0} more.";
    var f = @"a ""b"" c"; var g = """raw "text" """;`;
  expect(textsIn(source).map((t) => t.text)).toEqual(["one, or", "b", "At most {} of {these}.", "Two ", 'said "so" and {} more.', 'a "b" c', 'raw "text" ']);
});
