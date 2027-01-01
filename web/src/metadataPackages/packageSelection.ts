import type { ConfigurationPackage, MetadataImportResult } from "@/api/queries";
import { sectionLabels, type Section } from "./packageModel";

/** One thing a package holds that can be left out: a list, a whole type with its fields and rules, a policy and so on. */
export interface PackageEntry {
  /** Unique within the package. */
  id: string;
  section: Section;
  key: string;
  name: string;
}

const sections = Object.keys(sectionLabels) as Section[];
const idOf = (section: Section, key: string) => `${section}:${key}`;
const isObject = (value: unknown): value is Record<string, unknown> => typeof value === "object" && value !== null && !Array.isArray(value);
/** Files can hold anything, so nothing about them is taken for granted. */
const listOf = (value: unknown): Record<string, unknown>[] => (Array.isArray(value) ? value.filter(isObject) : []);
const text = (value: unknown) => (typeof value === "string" && value !== "" ? value : null);

/** What a package holds, in its own order. Entries without a key aren't listed: they always go along, for the server to report. */
export function entriesOf(pkg: ConfigurationPackage): PackageEntry[] {
  const seen = new Set<string>();
  return sections.flatMap((section) =>
    listOf(pkg[section]).flatMap((item) => {
      const key = text(item.key);
      if (key === null || seen.has(idOf(section, key))) return [];
      seen.add(idOf(section, key));
      return [{ id: idOf(section, key), section, key, name: text(item.name) ?? key }];
    }),
  );
}

/** The package with only the chosen entries. A section with nothing left goes too, so it needs no permission to import. */
export function selectFrom(pkg: ConfigurationPackage, chosen: ReadonlySet<string>): ConfigurationPackage {
  if (entriesOf(pkg).every((entry) => chosen.has(entry.id))) return pkg;
  const result: Record<string, unknown> = { ...pkg };
  for (const section of sections) {
    const items: unknown = pkg[section];
    if (!Array.isArray(items)) continue;
    const kept = items.filter((item: unknown) => !isObject(item) || text(item.key) === null || chosen.has(idOf(section, item.key as string)));
    result[section] = kept.length > 0 ? kept : null;
  }
  return result as ConfigurationPackage;
}

/**
 * The entries each entry uses, by id. Fields named in conditions and patches are found by their name alone, and statuses
 * aren't looked for, so this is a help in choosing: the import is what checks.
 */
function usesOf(pkg: ConfigurationPackage): Map<string, Set<string>> {
  const types = new Map(listOf(pkg.types).map((type) => [text(type.key), type]));
  const uses = new Map<string, Set<string>>();
  for (const section of sections) {
    for (const item of listOf(pkg[section])) {
      const key = text(item.key);
      if (key === null) continue;
      const used = new Set<string>();
      const json = JSON.stringify(item);
      const add = (from: Section, value: unknown) => {
        const name = text(value);
        if (name !== null) used.add(idOf(from, name));
      };
      // Every environment has the built-in types, so what a package adds to one only counts when a field of it is named.
      const addType = (value: unknown) => {
        const visited = new Set<string>();
        for (let name = text(value); name !== null && !visited.has(name); name = text(types.get(name)?.parentKey)) {
          visited.add(name);
          const type = types.get(name);
          if (!type) return;
          const isNamed = listOf(type.fields).some((field) => text(field.key) !== null && (json.includes(`ext.${String(field.key)}"`) || json.includes(`"${String(field.key)}"`)));
          if (text(type.parentKey) !== null || isNamed) add("types", name);
        }
      };

      if (section === "types") {
        addType(item.parentKey);
        for (const field of listOf(item.fields)) {
          add("valueLists", field.listKey);
          addType(field.referenceTypeKey);
        }
        if (isObject(item.lifecycle)) add("valueLists", item.lifecycle.statusListKey);
      } else {
        addType(item.typeKey);
        add("slaCalendars", item.calendarKey);
        add("approvalPolicies", item.approvalPolicyKey);
        for (const question of listOf(item.questions)) add("valueLists", question.listKey);
        for (const action of listOf(item.actions)) addType(action.typeKey);
      }
      used.delete(idOf(section, key));
      uses.set(idOf(section, key), used);
    }
  }
  return uses;
}

/** Entries of the package that aren't chosen but that the chosen ones use, directly or through each other. */
export function missingUses(pkg: ConfigurationPackage, chosen: ReadonlySet<string>): PackageEntry[] {
  const uses = usesOf(pkg);
  const missing = new Set<string>();
  const queue = [...chosen];
  for (let id = queue.pop(); id !== undefined; id = queue.pop()) {
    for (const used of uses.get(id) ?? []) {
      if (chosen.has(used) || missing.has(used)) continue;
      missing.add(used);
      queue.push(used);
    }
  }
  return entriesOf(pkg).filter((entry) => missing.has(entry.id));
}

const sectionOfKind: Record<string, Section> = {
  valueList: "valueLists",
  type: "types",
  field: "types",
  rule: "types",
  lifecycle: "types",
  slaCalendar: "slaCalendars",
  slaPolicy: "slaPolicies",
  approvalPolicy: "approvalPolicies",
  catalogItem: "catalogItems",
  command: "commands",
  cmdbCommand: "cmdbCommands",
  automationRule: "automationRules",
};

/** The entries a check found can't be imported. A field or rule (`type.key`) counts for its type, which goes as a whole. */
export function refusedEntries(result: MetadataImportResult): Set<string> {
  const refused = new Set<string>();
  for (const { kind, key, outcome } of result.items) {
    const section = sectionOfKind[kind];
    if (section && (outcome === "Conflict" || outcome === "Invalid")) refused.add(idOf(section, section === "types" ? (key.split(".")[0] ?? key) : key));
  }
  return refused;
}
