import { existsSync, readdirSync, readFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { de } from "./de";
import { es } from "./es";
import { fr } from "./fr";
import { known, loadLanguage, locale, midSentence, plural, rich, shipped, t } from "./i18n";
import { LanguageSelect, NotificationLanguage } from "./LanguageSelect";
import { languageStorageKey, localeFor, preferredLanguage, readLanguage, saveLanguage } from "./languages";
import { textsIn } from "./refusals/csharpText";
import { pageLanguage } from "./translatedPages";

const server = vi.hoisted(() => ({ told: [] as string[], language: null as string | null, refuses: false }));
vi.mock("@/api/queries", () => ({
  useNotificationPreferences: () => ({ data: { emailMuted: [], emailAvailable: true, language: server.language } }),
  useSetNotificationLanguage: () => ({
    mutate: (language: string, options?: { onSuccess: () => void }) => {
      server.told.push(language);
      if (!server.refuses) options?.onSuccess();
    },
    isPending: false,
    isError: server.refuses,
    error: new Error("The server is down."),
  }),
}));

afterEach(async () => {
  Object.assign(server, { told: [], language: null, refuses: false });
  localStorage.clear();
  await loadLanguage("en");
});

const files = (folder: string, extension: RegExp): string[] =>
  readdirSync(folder, { recursive: true, encoding: "utf8" })
    .filter((f) => extension.test(f) && !/\.test\.|(^|\/)(bin|obj|Migrations)\//.test(f))
    .map((f) => join(folder, f));
const placeholders = (text: string) => [...text.matchAll(/\{(\w+)\}/g)].map((m) => m[1]).sort();

describe.each([
  ["es", es],
  ["de", de],
  ["fr", fr],
])("%s", (_, translation) => {
  it("fills in the same values as the English text", () => {
    const wrong = Object.entries(translation.messages).filter(([key, text]) => text.trim() === "" || placeholders(text).join() !== placeholders(key).join());
    expect(wrong).toEqual([]);
    for (const [key, forms] of Object.entries(translation.plurals)) for (const text of [forms.one, forms.other]) expect(placeholders(text)).toEqual(placeholders(key));
    expect(Object.values(translation.shipped).filter((text) => text.trim() === "")).toEqual([]);
  });
});

it("translates only texts the app has", () => {
  const source = files("src", /\.tsx?$/)
    .filter((f) => !/i18n\/(es|de|fr)\.ts$/.test(f))
    .map((f) => readFileSync(f, "utf8"))
    .join("\n");
  const unused = [...Object.keys(es.messages), ...Object.keys(es.plurals)].filter((key) => !source.includes(JSON.stringify(key)) && !source.includes(`'${key}'`));
  expect(unused).toEqual([]);
});

it("translates only names the product ships with", () => {
  const source = ["../src/Modules/Noetrum.Modules.Metadata", "../src/Modules/Noetrum.Modules.Metadata.Contracts"]
    .flatMap((folder) => files(folder, /\.cs$/))
    .concat(...["CorePermissions.cs", "BuiltInRoles.cs"].map((f) => `../src/Noetrum.Authorization/${f}`), ...["Cmdb", "ServiceDesk"].map((m) => `../src/Modules/Noetrum.Modules.${m}/Application/${m}Settings.cs`))
    .map((f) => readFileSync(f, "utf8"))
    .join("\n");
  expect(Object.keys(es.shipped).filter((name) => !source.includes(`"${name}"`))).toEqual([]);
});

it("translates what agent pages say when a change worked, and the shipped types and fields of the CMDB", () => {
  const toasts = [...readFileSync("src/api/queries.ts", "utf8").matchAll(/success: "((?:Configuration item|Source unlinked|Relationship|Licence|Contract|Supplier|Article|Draft|Revision|Release|Changes|Report|Dashboard|Home page) ?[^"]*)"/g)].map((m) => m[1] ?? "");
  expect(toasts.length).toBeGreaterThan(9);
  expect(toasts.filter((text) => !Object.hasOwn(es.messages, text))).toEqual([]);
  const fields = readFileSync("../src/Modules/Noetrum.Modules.Metadata/Data/BuiltInCiFields.cs", "utf8");
  const types = readFileSync("../src/Modules/Noetrum.Modules.Metadata/Domain/CoreTypes.cs", "utf8");
  const names = [...fields.matchAll(/new\("\w+", "([^"]+)", FieldType/g), ...fields.matchAll(/Description: "([^"]+)"/g), ...types.matchAll(/new\(\w+, "([^"]+)", BaseFamily\.ConfigurationItem/g)].map((m) => m[1] ?? "");
  expect(names.length).toBeGreaterThan(60);
  expect(names.filter((name) => !Object.hasOwn(es.shipped, name))).toEqual([]);
});

it("loads the language before anything that has text", () => {
  const seen = new Set<string>();
  const visit = (file: string) => {
    if (seen.has(file)) return;
    seen.add(file);
    for (const [, path] of readFileSync(file, "utf8").matchAll(/^import (?!type )[^;]*?"([^"]+)";/gm)) {
      if (!path || !/^(\.|@\/)/.test(path) || path.endsWith(".css")) continue;
      const base = path.startsWith("@/") ? resolve("src", path.slice(2)) : resolve(dirname(file), path);
      const found = [".ts", ".tsx"].map((e) => base + e).find(existsSync);
      if (!found) throw new Error(`${file} imports ${path}, which isn't there.`);
      visit(found);
    }
  };
  visit(resolve("src/main.tsx"));
  const withText = [...seen].filter((f) => !/main\.tsx$|i18n\//.test(f) && /i18n\/i18n"/.test(readFileSync(f, "utf8")));
  expect(withText).toEqual([]);
});

it("translates what the pages for types and lists say when a change worked, and the lists the product ships with", () => {
  const toasts = [...readFileSync("src/api/configuration.ts", "utf8").matchAll(/success: "([^"]+)"/g)].map((m) => m[1] ?? "");
  expect(toasts.length).toBeGreaterThan(9);
  expect([...toasts, "Columns saved for everyone."].filter((text) => !Object.hasOwn(es.messages, text))).toEqual([]);
  const seeds = ["ItilListSeed", "BuiltInCiFields"].map((f) => readFileSync(`../src/Modules/Noetrum.Modules.Metadata/Data/${f}.cs`, "utf8")).join("\n");
  const lists = [...seeds.matchAll(/new\((?:Keys\.|ReservedLists\.)?\w+, "([^"]+)", "([^"]+)",\s/g)].flatMap((m) => [m[1] ?? "", m[2] ?? ""]);
  expect(lists.length).toBeGreaterThan(30);
  expect(lists.filter((name) => !Object.hasOwn(es.shipped, name))).toEqual([]);
});

it("is English without a translation", () => {
  expect(t("My requests")).toBe("My requests");
  expect(t("All|timeline")).toBe("All");
  expect(t("New {type}", { type: "Incident" })).toBe("New Incident");
  expect([plural(1, "{count} byte", "{count} bytes"), plural(2, "{count} byte", "{count} bytes")]).toEqual(["1 byte", "2 bytes"]);
});

it("uses the language that was loaded", async () => {
  await loadLanguage("de");
  expect(document.documentElement.lang).toBe("de");
  expect(t("My requests")).toBe("Meine Anfragen");
  expect(t("New {type}", { type: shipped("Incident") })).toBe("Störung erstellen");
  expect(plural(1, "{count} byte", "{count} bytes")).toBe("1 Byte");
  expect(known("Request submitted.")).toBe("Anfrage gesendet.");
  expect(known("Something nobody translated.")).toBe("Something nobody translated.");
  expect(locale()).toBe("de");
  expect(midSentence("Geplanter Beginn")).toBe("Geplanter Beginn");
});

it("fills in more than the count, and words the sentence by it", async () => {
  const skipped = (count: number) => plural(count, "{items} was skipped.", "{items} were skipped.", { items: plural(count, "{count} work item", "{count} work items") });
  expect([skipped(1), skipped(2)]).toEqual(["1 work item was skipped.", "2 work items were skipped."]);
  await loadLanguage("es");
  expect([skipped(1), skipped(2)]).toEqual(["Se ha omitido 1 ticket.", "Se han omitido 2 tickets."]);
});

it("leaves names an administrator chose alone, even unusual ones", async () => {
  await loadLanguage("es");
  expect(shipped("In progress")).toBe("En curso");
  expect(shipped("With the vendor")).toBe("With the vendor");
  expect(shipped("constructor")).toBe("constructor");
});

it("doesn't treat what's filled in as a text to fill in", async () => {
  await loadLanguage("fr");
  expect(t("Requested by {name} for {other}", { name: "{other}", other: "Ana" })).toBe("Demandé par {other} pour Ana");
});

it("puts elements in a text", async () => {
  await loadLanguage("fr");
  render(<p>{rich("Updated {when}", { when: <time>hier</time> })}</p>);
  expect(screen.getByText("hier").tagName).toBe("TIME");
  expect(screen.getByText(/Mis à jour/)).toHaveTextContent("Mis à jour : hier");
});

describe("the choice of language", () => {
  it("follows the browser unless one was chosen", () => {
    expect(preferredLanguage(["nl-NL", "de-AT", "en"])).toBe("de");
    expect(preferredLanguage(["nl", "ja"])).toBe("en");
    expect(readLanguage()).toBeUndefined();
    saveLanguage("fr");
    expect(readLanguage()).toBe("fr");
    localStorage.setItem(languageStorageKey, "toString");
    expect(readLanguage()).toBeUndefined();
  });

  it("writes dates as where the person is", () => {
    expect(localeFor("de", ["en-US", "de-AT"])).toBe("de-AT");
    expect(localeFor("es", ["en-US"])).toBe("es");
  });

  it("is made in the account menu and loads the app again", async () => {
    const reload = vi.fn();
    vi.stubGlobal("location", { ...window.location, reload });
    render(<LanguageSelect />);
    const select = screen.getByRole("combobox", { name: "Language" });
    expect(select).toHaveDisplayValue("Automatic");
    await userEvent.selectOptions(select, "Deutsch");
    expect(readLanguage()).toBe("de");
    await userEvent.selectOptions(select, "Automatic");
    expect(readLanguage()).toBeUndefined();
    expect(reload).toHaveBeenCalledTimes(2);
    expect(server.told).toEqual(["de", "en"]);
    vi.unstubAllGlobals();
  });

  it("isn't made when the server can't be told, which would leave emails in another language", async () => {
    server.refuses = true;
    render(<LanguageSelect />);
    await userEvent.selectOptions(screen.getByRole("combobox", { name: "Language" }), "Deutsch");
    expect(readLanguage()).toBeUndefined();
    expect(screen.getByRole("combobox", { name: "Language" })).toHaveDisplayValue("Automatic");
    expect(screen.getByRole("alert")).toHaveTextContent("The server is down.");
  });

  it("is told to the server once, when it doesn't know one yet", async () => {
    await loadLanguage("fr");
    const { rerender, unmount } = render(<NotificationLanguage />);
    rerender(<NotificationLanguage />);
    expect(server.told).toEqual(["fr"]);
    unmount();
    server.language = "de";
    render(<NotificationLanguage />);
    expect(server.told).toEqual(["fr"]);
  });
});

it("has the built-in roles, the permissions and the settings", () => {
  const root = resolve("..", "src");
  const named = (file: string, text: RegExp) =>
    textsIn(readFileSync(join(root, file), "utf8"))
      .map(({ text: found }) => found)
      .filter((found) => text.test(found));
  const sentences = /^[A-Z].*\.$/s;
  const names = /^[A-Z]/;
  const all = [
    ...named("Noetrum.Authorization/CorePermissions.cs", sentences),
    ...named("Noetrum.Authorization/BuiltInRoles.cs", names),
    ...named("Modules/Noetrum.Modules.Cmdb/Application/CmdbSettings.cs", names),
    ...named("Modules/Noetrum.Modules.ServiceDesk/Application/ServiceDeskSettings.cs", names),
  ];
  expect(all.length).toBeGreaterThan(100);
  expect(all.filter((text) => !Object.hasOwn(es.shipped, text))).toEqual([]);
});

it("marks pages that are still in English", async () => {
  expect(pageLanguage("/cmdb/import")).toBeUndefined();
  await loadLanguage("de");
  expect(["/cmdb/import", "/cmdb/identification", "/cmdb/precedence"].map(pageLanguage)).toEqual(["en", "en", "en"]);
  expect(["/portal", "/portal/new", "/approvals", "/work-items", "/work-items/1", "/work-items/1/impact", "/cmdb", "/cmdb/1", "/cmdb/1/impact", "/cmdb/licences/new", "/knowledge", "/knowledge/new", "/releases/1", "/chats", "/change-calendar", "/dashboard", "/reports", "/reports/transfer", "/dashboards/new", "/automation/new", "/commands", "/sla/policies/p1", "/approval-policies", "/catalog-items/new", "/recurring-tickets/1", "/announcements", "/automatic-assignment", "/types/incident", "/lists/new", "/list-columns", "/metadata-package", "/roles/agent", "/new-role", "/role-assignments", "/groups/1", "/people/1", "/integrations/webhooks/1", "/settings", "/audit", "/email-intake"].map(pageLanguage).filter(Boolean)).toEqual([]);
});

it("says how a ticket recurs, and what started an automation rule", async () => {
  vi.resetModules();
  await (await import("./i18n")).loadLanguage("de");
  const { defaultRecurrence, describeRecurrence } = await import("@/recurring/recurringModel");
  const weekly = defaultRecurrence("UTC");
  expect(describeRecurrence({ ...weekly, every: 2, weekdays: ["Monday", "Friday"] })).toBe("Alle 2 Wochen am Montag und Freitag um 08:00");
  expect(describeRecurrence({ ...weekly, unit: "Month", weekOfMonth: -1, weekdays: ["Tuesday"] })).toBe("Jeden Monat am letzten Dienstag um 08:00");
  const { triggerName } = await import("@/automation/ruleModel");
  expect(["workitem.created", "automation.scheduled", "something.new"].map(triggerName)).toEqual(["Erstellt", "Zeitplan", "something.new"]);
});

it("translates text made when a module loads", async () => {
  vi.resetModules();
  await (await import("./i18n")).loadLanguage("de");
  const { priorityChoices } = await import("@/workItems/priority");
  expect(priorityChoices[2]?.label).toBe("P3 – Normal");
  const { portalCatalog } = await import("@/portal/portalModel");
  const type = { key: "incident", name: "Incident", family: "WorkItem", isAbstract: false, parentKey: null } as Parameters<typeof portalCatalog>[0][number];
  expect(portalCatalog([type])[0]?.title).toBe("Problem melden");
});

it("words reports, and names what the server sends in English", async () => {
  vi.resetModules();
  await (await import("./i18n")).loadLanguage("de");
  const { describeReport, formatFigure, newReport, withLabels } = await import("@/reports/savedReportModel");
  expect(describeReport({ ...newReport, splitBy: "priority" })).toBe("Anzahl der Tickets nach Team und Priorität, letzte 30 Tage");
  expect(describeReport({ ...newReport, groupBy: null, days: 45 })).toBe("Anzahl der Tickets, letzte 45 Tage");
  expect(formatFigure("Rating", 4.25)).toMatch(/^4,[23]$/);
  const labels = (groupBy: "assigneeId" | "assignmentGroupId" | "stateCategory" | "typeKey", key: string | null, label: string, isOther = false) =>
    withLabels({ ...newReport, groupBy }, { from: null, to: "2027-01-01", total: 1, categories: [{ key, label, isOther, filter: null }], series: [{ key: null, label: "Tickets", isOther: false, values: [1] }], leftOut: 0 }).categories[0]?.label;
  expect(labels("stateCategory", "Resolved", "Resolved")).toBe("Gelöst");
  expect(labels("typeKey", "incident", "Incident")).toBe("Störung");
  expect(labels("assigneeId", null, "Unassigned")).toBe("Nicht zugewiesen");
  expect(labels("assignmentGroupId", null, "No group")).toBe("Keine Gruppe");
  expect(labels("assignmentGroupId", null, "Other", true)).toBe("Sonstiges");
  // A team that happens to have a shipped name keeps it.
  expect(labels("assignmentGroupId", "g-1", "Incident")).toBe("Incident");
});
