import type { CatalogOffer, CatalogOfferQuestion, SubmitCatalogRequest } from "@/api/catalog";
import type { PickedPerson } from "@/workItems/PersonPicker";
import { t } from "@/i18n/i18n";

/** What someone has entered so far: text for most questions, a list for multiple choice, a person when picked. */
export type Draft = string | string[] | PickedPerson | null | undefined;
export type Drafts = Readonly<Record<string, Draft>>;

const icons: Readonly<Record<string, string>> = {
  laptop: "💻",
  phone: "📱",
  monitor: "🖥️",
  printer: "🖨️",
  package: "📦",
  key: "🔑",
  mail: "✉️",
  building: "🏢",
  network: "🌐",
  person: "👤",
  calendar: "📅",
  tools: "🛠️",
};

export const iconNames: readonly string[] = Object.keys(icons);

const iconLabels: Readonly<Record<string, string>> = {
  laptop: t("Laptop|icon"),
  phone: t("Phone|icon"),
  monitor: t("Monitor|icon"),
  printer: t("Printer|icon"),
  package: t("Package|icon"),
  key: t("Key|icon"),
  mail: t("Mail|icon"),
  building: t("Building|icon"),
  network: t("Network|icon"),
  person: t("Person|icon"),
  calendar: t("Calendar|icon"),
  tools: t("Tools|icon"),
};

/** An icon's name as people read it. */
export const iconLabel = (name: string): string => iconLabels[name] ?? name;

/** The icon to show; names this version doesn't know get the plain one. */
export function iconFor(name: string | null | undefined): string {
  return (name && Object.hasOwn(icons, name) ? icons[name] : undefined) ?? "📋";
}

export interface CatalogGroup {
  category: string | null;
  label: string;
  offers: CatalogOffer[];
}

/** Offers matching the search and category, grouped by category; uncategorised ones last. */
export function groupOffers(offers: readonly CatalogOffer[], search = "", category = ""): CatalogGroup[] {
  const words = search.toLowerCase().split(/\s+/).filter(Boolean);
  const groups = new Map<string | null, CatalogGroup>();
  for (const offer of offers) {
    const text = `${offer.name} ${offer.summary ?? ""} ${offer.categoryLabel ?? ""}`.toLowerCase();
    if ((category !== "" && offer.category !== category) || !words.every((w) => text.includes(w))) continue;
    const group = groups.get(offer.category) ?? { category: offer.category, label: offer.categoryLabel ?? t("Other"), offers: [] };
    group.offers.push(offer);
    groups.set(offer.category, group);
  }
  return [...groups.values()].sort((a, b) => Number(a.category === null) - Number(b.category === null) || a.label.localeCompare(b.label));
}

function isBlank(draft: Draft): boolean {
  if (draft === null || draft === undefined) return true;
  return typeof draft === "string" ? draft.trim() === "" : Array.isArray(draft) && draft.length === 0;
}

/** The questions to show for the answers so far. One that depends on a hidden or unanswered question stays hidden. */
export function visibleQuestions(questions: readonly CatalogOfferQuestion[], drafts: Drafts): CatalogOfferQuestion[] {
  const answered = new Map<string, readonly string[]>();
  return questions.filter((q) => {
    if (q.showWhen && !(answered.get(q.showWhen.question) ?? []).some((v) => q.showWhen?.anyOf.includes(v))) return false;
    const draft = drafts[q.key];
    if (!isBlank(draft)) answered.set(q.key, Array.isArray(draft) ? draft : typeof draft === "string" ? [draft] : []);
    return true;
  });
}

function toAnswer(question: CatalogOfferQuestion, draft: Exclude<Draft, null | undefined>): unknown {
  if (Array.isArray(draft)) return draft;
  if (typeof draft !== "string") return draft.id;
  switch (question.type) {
    case "WholeNumber":
      return Number(draft);
    case "YesNo":
      return draft === "true";
    default:
      return draft.trim();
  }
}

export interface RequestInput {
  drafts: Drafts;
  requestedFor: PickedPerson | null;
  justification: string;
}

/** The request to send, or problems by path as the server names them. The server checks everything again. */
export function buildRequest(offer: CatalogOffer, input: RequestInput): { request: SubmitCatalogRequest } | { errors: Record<string, string> } {
  const errors: Record<string, string> = {};
  const answers: Record<string, unknown> = {};
  for (const question of visibleQuestions(offer.questions, input.drafts)) {
    const draft = input.drafts[question.key];
    if (draft === null || draft === undefined || isBlank(draft)) {
      if (question.required) errors[`answers.${question.key}`] = t("{field} is required.", { field: question.label });
    } else if (question.type === "WholeNumber" && !(typeof draft === "string" && /^\s*-?\d+\s*$/.test(draft) && Number.isSafeInteger(Number(draft)))) {
      errors[`answers.${question.key}`] = t("{field} must be a whole number.", { field: question.label });
    } else {
      answers[question.key] = toAnswer(question, draft);
    }
  }
  const justification = input.justification.trim();
  if (offer.requiresJustification && justification === "") errors.businessJustification = t("Say why you need this.");
  if (Object.keys(errors).length > 0) return { errors };
  return { request: { answers, requestedForId: input.requestedFor?.id ?? null, businessJustification: justification === "" ? null : justification } };
}
