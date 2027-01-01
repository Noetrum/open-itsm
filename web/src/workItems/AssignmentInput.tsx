import { FieldError } from "@/forms/FieldError";
import { invalidProps } from "@/forms/invalidProps";
import { useGroup, useGroups } from "@/api/queries";
import { Select } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { t } from "@/i18n/i18n";

export interface Assignment {
  groupId: string | null;
  assigneeId: string | null;
}

interface AssignmentInputProps {
  value: Assignment;
  onChange: (value: Assignment) => void;
  errors?: Readonly<Record<string, string>>;
}

/**
 * Assignment group, then an assignee from its members. Changing the group clears the assignee, since
 * the server only accepts members of the chosen group.
 */
export function AssignmentInput({ value, onChange, errors = {} }: AssignmentInputProps) {
  const groups = useGroups();
  const group = useGroup(value.groupId);
  const members = group.data?.members ?? [];
  const groupOptions = groups.data ?? [];
  // Keep a group the list no longer returns selectable, so the form shows what's stored.
  const unknownGroup = value.groupId !== null && !groupOptions.some((g) => g.id === value.groupId);

  return (
    <div className="grid gap-4 sm:grid-cols-2">
      <div className="grid gap-1.5">
        <Label htmlFor="edit-group">{t("Assignment group")}</Label>
        <Select
          id="edit-group"
          value={value.groupId ?? ""}
          {...invalidProps("edit-group", errors.assignmentGroupId)}
          disabled={groups.isPending}
          onChange={(e) => onChange({ groupId: e.target.value || null, assigneeId: null })}
        >
          <option value="">—</option>
          {unknownGroup && <option value={value.groupId ?? ""}>{value.groupId}</option>}
          {groupOptions.map((g) => (
            <option key={g.id} value={g.id}>
              {g.name}
            </option>
          ))}
        </Select>
        {groups.isError && <p className="text-sm text-destructive">{groups.error.message}</p>}
        <FieldError id="edit-group" message={errors.assignmentGroupId} />
      </div>
      <div className="grid gap-1.5">
        <Label htmlFor="edit-assignee">{t("Assignee")}</Label>
        <Select
          id="edit-assignee"
          value={value.assigneeId ?? ""}
          {...invalidProps("edit-assignee", errors.assigneeId)}
          disabled={value.groupId === null || group.isPending}
          onChange={(e) => onChange({ ...value, assigneeId: e.target.value || null })}
        >
          <option value="">{value.groupId === null ? t("Choose a group first") : t("Unassigned")}</option>
          {value.assigneeId !== null && !members.some((m) => m.personId === value.assigneeId) && (
            <option value={value.assigneeId}>{group.isPending ? t("Loading…") : t("Not a member")}</option>
          )}
          {members.map((m) => (
            <option key={m.personId} value={m.personId}>
              {m.displayName}
            </option>
          ))}
        </Select>
        {group.isError && <p className="text-sm text-destructive">{group.error.message}</p>}
        <FieldError id="edit-assignee" message={errors.assigneeId} />
      </div>
    </div>
  );
}
