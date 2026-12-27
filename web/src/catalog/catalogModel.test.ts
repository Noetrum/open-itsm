import { describe, expect, it } from "vitest";
import type { CatalogOffer, CatalogOfferQuestion } from "@/api/catalog";
import { buildRequest, groupOffers, iconFor, visibleQuestions } from "./catalogModel";

const question = (key: string, extra: Partial<CatalogOfferQuestion> = {}): CatalogOfferQuestion => ({
  key,
  label: key,
  type: "Text",
  required: false,
  help: null,
  options: [],
  showWhen: null,
  ...extra,
});

const offer = (key: string, extra: Partial<CatalogOffer> = {}): CatalogOffer => ({
  key,
  name: key,
  summary: null,
  description: null,
  category: null,
  categoryLabel: null,
  icon: null,
  needsApproval: false,
  requiresJustification: false,
  questions: [],
  ...extra,
});

const input = { requestedFor: null, justification: "" };

describe("groupOffers", () => {
  const offers = [
    offer("other"),
    offer("software", { name: "Install software", category: "software", categoryLabel: "Software" }),
    offer("laptop", { name: "New laptop", summary: "For new starters", category: "hardware", categoryLabel: "Hardware" }),
  ];

  it("groups by category in label order, uncategorised last", () => {
    expect(groupOffers(offers).map((g) => g.label)).toEqual(["Hardware", "Software", "Other"]);
  });

  it("needs every search word, in the name, summary or category", () => {
    expect(groupOffers(offers, "LAPTOP starters").flatMap((g) => g.offers.map((o) => o.key))).toEqual(["laptop"]);
    expect(groupOffers(offers, "laptop printer")).toEqual([]);
    expect(groupOffers(offers, "", "software").map((g) => g.label)).toEqual(["Software"]);
  });
});

describe("visibleQuestions", () => {
  const questions = [
    question("dock", { type: "YesNo" }),
    question("kind", { type: "Choice", showWhen: { question: "dock", anyOf: ["true"] } }),
    question("detail", { showWhen: { question: "kind", anyOf: ["other"] } }),
  ];
  const shown = (drafts: Record<string, string>) => visibleQuestions(questions, drafts).map((q) => q.key);

  it("follows a chain of answers, and a hidden answer reveals nothing", () => {
    expect(shown({})).toEqual(["dock"]);
    expect(shown({ dock: "true" })).toEqual(["dock", "kind"]);
    expect(shown({ dock: "true", kind: "other" })).toEqual(["dock", "kind", "detail"]);
    expect(shown({ dock: "false", kind: "other" })).toEqual(["dock"]);
  });

  it("matches any of several choices", () => {
    const multi = [question("systems", { type: "MultiChoice" }), question("ledger", { showWhen: { question: "systems", anyOf: ["erp"] } })];
    expect(visibleQuestions(multi, { systems: ["crm"] })).toHaveLength(1);
    expect(visibleQuestions(multi, { systems: ["crm", "erp"] })).toHaveLength(2);
  });
});

describe("buildRequest", () => {
  it("sends each answer in the type the API expects and leaves hidden ones out", () => {
    const item = offer("x", {
      questions: [
        question("count", { type: "WholeNumber" }),
        question("temporary", { type: "YesNo" }),
        question("until", { type: "Date", required: true, showWhen: { question: "temporary", anyOf: ["true"] } }),
        question("owner", { type: "Person" }),
        question("extras", { type: "MultiChoice" }),
        question("note"),
      ],
    });
    const drafts = { count: "0", temporary: "false", until: "2027-01-01", owner: { id: "p-1", displayName: "Pat" }, extras: ["a"], note: "  hi " };
    expect(buildRequest(item, { ...input, drafts, requestedFor: { id: "p-2", displayName: "Sam" } })).toEqual({
      request: { answers: { count: 0, temporary: false, owner: "p-1", extras: ["a"], note: "hi" }, requestedForId: "p-2", businessJustification: null },
    });
  });

  it("names what is missing or wrong by path", () => {
    const item = offer("x", { requiresJustification: true, questions: [question("model", { label: "Model", required: true }), question("count", { type: "WholeNumber", label: "Count" })] });
    expect(buildRequest(item, { ...input, drafts: { model: " ", count: "1.5" } })).toEqual({
      errors: { "answers.model": "Model is required.", "answers.count": "Count must be a whole number.", businessJustification: "Say why you need this." },
    });
  });
});

it("falls back to the plain icon for unknown names", () => {
  expect(iconFor("laptop")).toBe("💻");
  expect(iconFor("constructor")).toBe(iconFor(null));
});
