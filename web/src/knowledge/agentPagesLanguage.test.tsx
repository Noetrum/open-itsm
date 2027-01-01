import { beforeAll, expect, it, vi } from "vitest";

// Labels are made when a module loads, so the language is loaded before the modules under test.
beforeAll(async () => {
  vi.resetModules();
  await (await import("@/i18n/i18n")).loadLanguage("de");
});

it("selects the whole placeholder that the editor inserts, however long it is", async () => {
  const { insertLink, insertTable } = await import("@/markdown/textEdits");
  const selectedBy = ({ insert, from, start, end }: { insert: string; from: number; start: number; end: number }) => insert.slice(start - from, end - from);
  const empty = { text: "", start: 0, end: 0 };
  expect(selectedBy(insertTable(empty))).toBe("Spalte 1");
  expect(selectedBy(insertLink(empty))).toBe("Linktext");
  const address = "https://example.test";
  expect(insertLink({ text: address, start: 0, end: address.length }).insert).toBe(`[Linktext](${address})`);
});

it("words an article's audience, its mistakes and a release's warnings in the language", async () => {
  const { articleLimits, audienceLabel, validateArticle } = await import("./knowledgeModel");
  const { changeWarning } = await import("@/releases/releaseModel");
  expect(audienceLabel("Internal")).toBe("Nur Mitarbeitende");
  expect(validateArticle({ title: "", summary: null, audience: null, body: "x".repeat(articleLimits.body + 1) })).toEqual({ title: "Ein Titel ist erforderlich.", body: "Texte dürfen höchstens 100.000 Zeichen lang sein." });
  const unplanned = { plannedStartAt: null, plannedEndAt: null };
  expect(changeWarning({ ...unplanned, stateCategory: "Active" }, { ...unplanned, status: "Completed" })).toBe("Noch offen");
});
