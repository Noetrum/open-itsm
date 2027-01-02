import type { ResolvedType } from "@/api/client";
import type { AddFieldRequest, FieldDefinition, FieldType, TypeSummary } from "@/api/configuration";
import { builderFields, type BuilderField } from "@/automation/conditionModel";
import { ciFields } from "@/workItems/fieldCatalog";
import { isKey, keyRule } from "./keys";
import { toFieldTexts, toFieldTranslations, type FieldTexts } from "./translations";
import { locale, shipped, t } from "@/i18n/i18n";

export const typeLimits = { name: 100, description: 1000 } as const;
export const fieldLimits = { label: 100, description: 1000, options: 500, option: 100, maxLength: 100_000 } as const;

export const familyLabels: Readonly<Record<TypeSummary["family"], string>> = {
  WorkItem: t("Work items"),
  ConfigurationItem: t("Configuration items"),
  Record: t("Records|family"),
};

export interface TypeRow {
  type: TypeSummary;
  /** How far below its family's root the type is. */
  depth: number;
}

/** A family's types as a tree in reading order: each type followed by the types derived from it, by name. */
export function typeTree(types: readonly TypeSummary[], family: TypeSummary["family"]): TypeRow[] {
  const members = types.filter((t) => t.family === family);
  const keys = new Set(members.map((t) => t.key));
  const under = (parent: string | null, depth: number): TypeRow[] =>
    // Deeper than any real tree: stops a loop that bad data could cause.
    depth > 32
      ? []
      : members
          .filter((t) => (parent === null ? !t.parentKey || !keys.has(t.parentKey) : t.parentKey === parent))
          .sort((a, b) => shipped(a.name).localeCompare(shipped(b.name), locale()))
          .flatMap((type) => [{ type, depth }, ...under(type.key, depth + 1)]);
  return under(null, 0);
}

export const fieldTypeLabels: Readonly<Record<FieldType, string>> = {
  Text: t("Text"),
  LongText: t("Long text"),
  WholeNumber: t("Whole number"),
  Number: t("Number|value"),
  Boolean: t("Yes or no"),
  Date: t("Date"),
  DateTime: t("Date and time"),
  Choice: t("One choice"),
  MultiChoice: t("Several choices"),
  Person: t("Person"),
  Group: t("Group"),
  Reference: t("Another record"),
};

/** Names a type of field; the API may gain ones this version doesn't know. */
export const fieldTypeLabel = (type: string) => (fieldTypeLabels as Readonly<Record<string, string>>)[type] ?? type;

export const isChoice = (type: FieldType) => type === "Choice" || type === "MultiChoice";
export const isText = (type: FieldType) => type === "Text" || type === "LongText";

export type Requirement = "never" | "always" | "when";

export interface FieldInputValues {
  key: string;
  label: string;
  type: FieldType;
  description: string;
  requirement: Requirement;
  requiredWhen: Record<string, unknown> | null;
  /** False while the condition is edited as JSON that doesn't parse. */
  conditionValid: boolean;
  /** Empty to use the options typed here. */
  listKey: string;
  /** One option per line. */
  options: string;
  referenceTypeKey: string;
  maxLength: string;
  isIndexed: boolean;
  sortOrder: string;
  translations: FieldTexts;
}

/** The longest text the server takes when a field has no limit of its own (RecordValidator). */
const usualMaxLength = (type: FieldType) => (type === "Text" ? 500 : 100_000);

/** A saved field as the form edits it. */
export const toFieldInput = (field: FieldDefinition): FieldInputValues => ({
  key: field.key,
  label: field.label,
  type: field.type,
  description: field.description ?? "",
  requirement: field.isRequired ? "always" : field.requiredWhen ? "when" : "never",
  requiredWhen: (field.requiredWhen as Record<string, unknown> | null | undefined) ?? null,
  conditionValid: true,
  listKey: field.listKey ?? "",
  options: field.options.join("\n"),
  referenceTypeKey: field.referenceTypeKey ?? "",
  maxLength: field.maxLength ? String(field.maxLength) : "",
  isIndexed: field.isIndexed,
  sortOrder: String(field.sortOrder),
  translations: toFieldTexts(field.translations),
});

/** The options typed in the form, one per line. */
export const typedOptions = (input: Pick<FieldInputValues, "type" | "listKey" | "options">): string[] =>
  isChoice(input.type) && input.listKey === "" ? input.options.split("\n").map((o) => o.trim()).filter(Boolean) : [];

/**
 * The request, or messages by the server's field names. A saved field may only change in ways that keep the values
 * records already hold valid.
 */
export function buildField(input: FieldInputValues, saved?: FieldDefinition): { request: AddFieldRequest } | { errors: Record<string, string> } {
  const errors: Record<string, string> = {};
  if (input.label.trim() === "") errors.label = t("Enter a label.");
  if (!isKey(input.key)) errors.key = keyRule;
  const options = typedOptions(input);
  if (isChoice(input.type) && input.listKey === "") {
    if (options.length === 0) errors.options = t("Enter at least one option.");
    else if (options.length > fieldLimits.options) errors.options = t("Enter at most {max} options.", { max: fieldLimits.options });
    else if (new Set(options).size !== options.length) errors.options = t("Each option may appear once.");
    else if (options.some((o) => o.length > fieldLimits.option)) errors.options = t("Options can have at most {max} characters.", { max: fieldLimits.option });
  }
  if (input.type === "Reference" && input.referenceTypeKey === "") errors.referenceTypeKey = t("Choose a type.");
  const maxLength = input.maxLength.trim() === "" ? null : Number(input.maxLength);
  if (isText(input.type) && maxLength !== null && (!Number.isInteger(maxLength) || maxLength < 1 || maxLength > fieldLimits.maxLength)) {
    errors.maxLength = t("Enter a whole number from 1 to {max}.", { max: fieldLimits.maxLength.toLocaleString(locale()) });
  }
  if (saved) {
    const removed = saved.options.filter((o) => !options.includes(o));
    if (removed.length > 0) errors.options = t("Records may use these options, so keep them: {options}.", { options: removed.join(", ") });
    const longest = saved.maxLength ?? usualMaxLength(saved.type);
    if (isText(input.type) && !errors.maxLength && (maxLength ?? usualMaxLength(input.type)) < longest) errors.maxLength = t("Records may hold longer text, so this can't go below {min}.", { min: longest.toLocaleString(locale()) });
  }
  const sortOrder = Number(input.sortOrder.trim() || "0");
  if (!Number.isInteger(sortOrder)) errors.sortOrder = t("Enter a whole number.");
  if (input.requirement === "when") {
    if (!input.conditionValid) errors.requiredWhen = t("The condition isn't valid JSON.");
    else if (input.requiredWhen === null) errors.requiredWhen = t("Add a condition, or choose another option.");
  }
  if (Object.keys(errors).length > 0) return { errors };
  const description = input.description.trim();
  return {
    request: {
      key: input.key,
      label: input.label.trim(),
      type: input.type,
      description: description || null,
      isRequired: input.requirement === "always",
      requiredWhen: input.requirement === "when" ? input.requiredWhen : null,
      options: isChoice(input.type) && input.listKey === "" ? options : null,
      listKey: isChoice(input.type) && input.listKey !== "" ? input.listKey : null,
      referenceTypeKey: input.type === "Reference" ? input.referenceTypeKey : null,
      maxLength: isText(input.type) ? maxLength : null,
      isIndexed: input.isIndexed,
      sortOrder,
      // Always sent, because leaving them out keeps the saved ones.
      translations: toFieldTranslations(description ? input.translations : { ...input.translations, description: {} }, options),
    },
  };
}

/** What a type's own conditions (required when, rules) can test: the record alone, with no event as in automation. */
export function recordConditionFields(type: Pick<ResolvedType, "family" | "fields" | "coreFields" | "lifecycle">): BuilderField[] {
  const statuses = (type.lifecycle?.statuses ?? []).map((s) => ({ key: s.key, label: shipped(s.label) }));
  const all = builderFields(type.fields, statuses, type.coreFields)
    .filter((f) => !f.path.startsWith("event."))
    .map((f) => ({ ...f, trackedChange: false }));
  if (type.family === "WorkItem") return all;
  const own = all.filter((f) => f.path.startsWith("ext."));
  if (type.family !== "ConfigurationItem") return own;
  return [
    { path: "name", label: t("Name"), kind: "text", trackedChange: false },
    { path: "description", label: t("Description"), kind: "text", trackedChange: false },
    ...ciFields.map((f): BuilderField => ({ path: f.path, label: f.label, kind: f.kind === "group" ? "group" : "choice", choices: f.choices, trackedChange: false })),
    ...own,
  ];
}
