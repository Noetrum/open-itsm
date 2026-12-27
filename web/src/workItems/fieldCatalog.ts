import type { ResolvedType } from "@/api/client";

export type WorkItemFieldKind = "text" | "longText" | "number" | "wholeNumber" | "level" | "boolean" | "date" | "dateTime" | "choice" | "multiChoice" | "person" | "group" | "reference";

export interface FieldChoice {
  key: string;
  label: string;
  /** The parent field's value this choice belongs to (a subcategory's category). */
  parentKey?: string | null;
}

/** A work item field an admin or agent can pick by name, whether built in or added by an administrator. */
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

interface FieldOptions {
  /** Also offers retired statuses and choices, which older items may still hold. */
  includeRetired?: boolean;
}

/** The fields people set on a type's items, apart from the title and description they wrote. */
export function editableFields(type: Pick<ResolvedType, "lifecycle" | "coreFields" | "fields">, { includeRetired = false }: FieldOptions = {}): WorkItemField[] {
  const offered = <T extends { label: string; isActive: boolean }>(choices: readonly T[]): T[] =>
    includeRetired ? choices.map((c) => (c.isActive ? c : { ...c, label: `${c.label} (retired)` })) : choices.filter((c) => c.isActive);
  return [
    {
      path: "status",
      label: "Status",
      kind: "choice",
      choices: offered(type.lifecycle?.statuses ?? []).map((s) => ({ key: s.key, label: s.label })),
      clearable: false,
    },
    { path: "priority", label: "Priority", kind: "level", choices: priorityChoices, clearable: false },
    { path: "assignmentGroupId", label: "Assignment group", kind: "group", choices: [], clearable: true },
    { path: "assigneeId", label: "Assignee", kind: "person", choices: [], clearable: true },
    ...type.coreFields.map(
      (f): WorkItemField => ({
        path: f.path,
        label: f.label,
        kind: coreKinds[f.kind],
        choices:
          f.kind === "Level"
            ? f.levels.map((l) => ({ key: String(l.value), label: `${l.value} – ${l.label}` }))
            : offered(f.choices).map((c) => ({ key: c.key, label: c.label, parentKey: c.parentKey })),
        parentPath: f.parentPath ?? undefined,
        maxLength: f.maxLength ?? undefined,
        clearable: true,
      }),
    ),
    ...type.fields.map(
      (f): WorkItemField => ({
        path: `ext.${f.key}`,
        label: f.label,
        kind: extKinds[f.type],
        choices: f.choices.length > 0 ? offered(f.choices).map((c) => ({ key: c.key, label: c.label })) : f.options.map((o) => ({ key: o, label: o })),
        maxLength: f.maxLength ?? undefined,
        clearable: true,
      }),
    ),
  ];
}
