import type { SaveValueList, ValueList } from "@/api/configuration";
import { toTranslations, type Texts } from "./translations";
import { isValueKey, valueKeyFromLabel, valueKeyRule } from "./keys";
import { t } from "@/i18n/i18n";

export const listLimits = { name: 100, description: 1000, label: 100, values: 500 } as const;

export type StateCategory = NonNullable<ValueList["values"][number]["stateCategory"]>;

/** A value as the form edits it. */
export interface ValueRow {
  /** Identifies the row while editing; keys can change until they're saved. */
  id: number;
  key: string;
  /** Typed rather than made from the label. */
  keyFixed: boolean;
  /** Already on the server, so its key is permanent and it can't be removed. */
  saved: boolean;
  label: string;
  isActive: boolean;
  stateCategory: StateCategory | null;
  parentKey: string | null;
  translations: Texts;
}

export const toRows = (list: ValueList | undefined): ValueRow[] =>
  (list?.values ?? []).map((v, id) => ({
    id,
    key: v.key,
    keyFixed: true,
    saved: true,
    label: v.label,
    isActive: v.isActive,
    stateCategory: v.stateCategory ?? null,
    parentKey: v.parentKey ?? null,
    translations: v.translations ?? {},
  }));

export function newRow(rows: readonly ValueRow[]): ValueRow {
  return { id: Math.max(-1, ...rows.map((r) => r.id)) + 1, key: "", keyFixed: false, saved: false, label: "", isActive: true, stateCategory: null, parentKey: null, translations: {} };
}

export const rowKey = (row: ValueRow) => (row.keyFixed ? row.key : valueKeyFromLabel(row.label));

export function move<T>(items: readonly T[], index: number, delta: -1 | 1): T[] {
  const next = [...items];
  const [item] = next.splice(index, 1);
  if (item !== undefined) next.splice(index + delta, 0, item);
  return next;
}

export interface ListInput {
  name: string;
  description: string;
  rows: readonly ValueRow[];
  /** The values are statuses, so each needs a state. */
  isStatusList: boolean;
  /** Whether the form offers to translate the values. */
  isTranslatable: boolean;
}

/** Statuses and catalog categories come from the server by name, so translations of them would have no effect. */
export const translatesValues = (list: ValueList | undefined, isStatusList: boolean) => !isStatusList && list?.usedBy.includes("service catalog categories") !== true;

/** The request, or messages by path (`name`, `items`, `items[2].label`), as the server names them. */
export function buildList({ name, description, rows, isStatusList, isTranslatable }: ListInput): { list: SaveValueList } | { errors: Record<string, string> } {
  const errors: Record<string, string> = {};
  if (name.trim() === "") errors.name = t("Enter a name.");
  if (rows.length === 0) errors.items = t("Add at least one value.");
  const keys = new Set<string>();
  const labels = new Set<string>();
  rows.forEach((row, i) => {
    const key = rowKey(row);
    const label = row.label.trim();
    if (label === "") errors[`items[${i}].label`] = t("Enter a label.");
    else if (labels.has(`${row.parentKey ?? ""}\n${label.toUpperCase()}`)) errors[`items[${i}].label`] = t("Another value has this label.");
    if (label !== "" || row.keyFixed) {
      if (!isValueKey(key)) errors[`items[${i}].key`] = valueKeyRule;
      else if (keys.has(key)) errors[`items[${i}].key`] = t("Another value has this key.");
    }
    if (isStatusList && row.stateCategory === null) errors[`items[${i}].stateCategory`] = t("Choose a state.");
    keys.add(key);
    labels.add(`${row.parentKey ?? ""}\n${label.toUpperCase()}`);
  });
  if (Object.keys(errors).length > 0) return { errors };
  return {
    list: {
      name: name.trim(),
      description: description.trim() || null,
      // Without sort orders the server keeps the values in the order sent.
      items: rows.map((row) => ({
        key: rowKey(row),
        label: row.label.trim(),
        sortOrder: null,
        isActive: row.isActive,
        stateCategory: isStatusList ? row.stateCategory : null,
        parentKey: row.parentKey,
        // Left out, the server keeps what it has.
        ...(isTranslatable && { translations: toTranslations(row.translations) }),
      })),
    },
  };
}
