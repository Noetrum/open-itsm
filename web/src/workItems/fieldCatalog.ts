import type { ResolvedType } from "@/api/client";
import { shipped, t } from "@/i18n/i18n";

export type WorkItemFieldKind = "text" | "longText" | "number" | "wholeNumber" | "level" | "boolean" | "date" | "dateTime" | "choice" | "multiChoice" | "person" | "group" | "reference";

export interface FieldChoice {
  key: string;
  label: string;
  /** The parent field's value this choice belongs to (a subcategory's category). */
  parentKey?: string | null;
}

/** A work item or configuration item field an admin or agent can pick by name, whether built in or added by an administrator. */
export interface WorkItemField {
  /** Where the API keeps it: `priority`, `category` or `ext.<key>`. */
  path: string;
  label: string;
  kind: WorkItemFieldKind;
  /** Active choices of a choice field, or a level's numbers. */
  choices: readonly FieldChoice[];
  parentPath?: string;
  maxLength?: number;
  /** Whether it can be emptied; status and priority always hold a value. */
  clearable: boolean;
}

const coreKinds = { Choice: "choice", Level: "level", Boolean: "boolean", LongText: "longText", Person: "person", DateTime: "dateTime" } as const;

const extKinds = {
  Text: "text",
  LongText: "longText",
  WholeNumber: "wholeNumber",
  Number: "number",
  Boolean: "boolean",
  Date: "date",
  DateTime: "dateTime",
  Choice: "choice",
  MultiChoice: "multiChoice",
  Person: "person",
  Group: "group",
  Reference: "reference",
} as const;

const priorityChoices = [1, 2, 3, 4, 5].map((p) => ({ key: String(p), label: `P${p}` }));

const ciStatuses = [
  { key: "Active", label: t("Active|configuration item") },
  { key: "Inactive", label: t("Inactive|configuration item") },
  { key: "Retired", label: t("Retired|configuration item") },
] as const satisfies readonly FieldChoice[];

/** A configuration item's status as people read it. Unknown ones are shown as they are. */
export const ciStatusName = (status: string): string => ciStatuses.find((s) => s.key === status)?.label ?? status;

/** What every configuration item has, whatever its type. */
export const ciFields: readonly WorkItemField[] = [
  { path: "status", label: t("Status"), kind: "choice", choices: ciStatuses, clearable: false },
  { path: "ownerGroupId", label: t("Support group"), kind: "group", choices: [], clearable: true },
];

/** What people wrote on an item, which a bulk update can replace but a saved command can't. */
export const textFields = (type: { family?: ResolvedType["family"] }): WorkItemField[] => [
  type.family === "ConfigurationItem"
    ? { path: "name", label: t("Name"), kind: "text", choices: [], clearable: false }
    : { path: "title", label: t("Title"), kind: "text", choices: [], clearable: false },
  { path: "description", label: t("Description"), kind: "longText", choices: [], clearable: true },
];

/** Choices by the names shown in the chosen language, for lists the product ships with. */
const named = <T extends { label: string }>(choices: readonly T[]): T[] => choices.map((c) => ({ ...c, label: shipped(c.label) }));

interface FieldOptions {
  /** Also offers retired statuses and choices, which older items may still hold. */
  includeRetired?: boolean;
}

/** The fields people set on a type's items, apart from the title or name and the description they wrote. */
export function editableFields(type: Pick<ResolvedType, "lifecycle" | "coreFields" | "fields"> & { family?: ResolvedType["family"] }, { includeRetired = false }: FieldOptions = {}): WorkItemField[] {
  const offered = <T extends { label: string; isActive: boolean }>(choices: readonly T[]): T[] =>
    includeRetired ? choices.map((c) => (c.isActive ? c : { ...c, label: t("{name} (retired)", { name: c.label }) })) : choices.filter((c) => c.isActive);
  const extension = type.fields.map(
    (f): WorkItemField => ({
      path: `ext.${f.key}`,
      label: shipped(f.label),
      kind: extKinds[f.type],
      choices: f.choices.length > 0 ? offered(named(f.choices)).map((c) => ({ key: c.key, label: c.label })) : f.options.map((o) => ({ key: o, label: o })),
      maxLength: f.maxLength ?? undefined,
      clearable: true,
    }),
  );
  if (type.family === "ConfigurationItem") return [...ciFields, ...extension];
  return [
    {
      path: "status",
      label: t("Status"),
      kind: "choice",
      choices: offered(named(type.lifecycle?.statuses ?? [])).map((s) => ({ key: s.key, label: s.label })),
      clearable: false,
    },
    { path: "priority", label: t("Priority"), kind: "level", choices: priorityChoices, clearable: false },
    { path: "assignmentGroupId", label: t("Assignment group"), kind: "group", choices: [], clearable: true },
    { path: "assigneeId", label: t("Assignee"), kind: "person", choices: [], clearable: true },
    ...type.coreFields.map(
      (f): WorkItemField => ({
        path: f.path,
        label: shipped(f.label),
        kind: coreKinds[f.kind],
        choices:
          f.kind === "Level"
            ? f.levels.map((l) => ({ key: String(l.value), label: `${l.value} – ${shipped(l.label)}` }))
            : offered(named(f.choices)).map((c) => ({ key: c.key, label: c.label, parentKey: c.parentKey })),
        parentPath: f.parentPath ?? undefined,
        maxLength: f.maxLength ?? undefined,
        clearable: true,
      }),
    ),
    ...extension,
  ];
}
