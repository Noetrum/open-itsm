import { useGroups, useMe, useType } from "@/api/queries";
import { editableFields, textFields } from "@/workItems/fieldCatalog";
import { describePatch } from "./patchRows";

/** What a command sets, by the names people know the fields and values by. */
export function PatchSummary({ typeKey, patch }: { typeKey: string; patch: Record<string, unknown> }) {
  const type = useType(typeKey);
  const canReadPeople = useMe().data?.permissions.some((p) => p.permission === "people.read") ?? false;
  const groups = useGroups({ enabled: canReadPeople });
  const text = describePatch(patch, type.data ? [...textFields(type.data), ...editableFields(type.data)] : [], new Map(groups.data?.map((g) => [g.id, g.name])));
  return <span title={text}>{text === "" ? "Note only" : text}</span>;
}
