import type { PatchDialect } from "@/workItemCommands/patchRows";
import type { WorkItemField } from "@/workItems/fieldCatalog";
import { editableFields } from "@/workItems/fieldCatalog";
import { parseAssignments } from "./actionModel";

const text = (path: string, label: string, kind: "text" | "longText", clearable: boolean): WorkItemField => ({ path, label, kind, choices: [], clearable });

/** A "Set fields" action's assignments: paths (`ext.site`, not nested) to values or JSON Logic expressions. */
export const ruleAssignments: PatchDialect = {
  // The server takes only these (AutomationRuleService.CoreSettablePaths); status and assignment have their own actions.
  fields: (type) => [
    ...editableFields(type).filter((f) => f.path === "priority" || f.path.startsWith("ext.")),
    text("title", "Title", "text", false),
    text("description", "Description", "longText", true),
  ],
  parse: (json) => {
    const result = parseAssignments(json);
    return "error" in result ? result : { patch: result.value ?? {} };
  },
  toRows: (patch) => Object.entries(patch).map(([path, value]) => ({ path, value })),
  fromRows: (rows) => Object.fromEntries(rows.filter((r) => r.value !== undefined).map((r) => [r.path, r.value])),
  jsonLabel: "Fields to set",
  jsonHint: 'Paths are title, description, priority or ext.<field>. A value may be a JSON Logic expression over the item, such as {"cat": ["[URGENT] ", {"var": "title"}]}.',
  hint: "To work a value out from the item, such as adding to its title, edit as JSON.",
  emptyText: "No fields yet.",
};
