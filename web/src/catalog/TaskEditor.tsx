import { useId } from "react";
import { Button } from "@/components/ui/button";
import { Input, Select, Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { itemLimits, type TaskRow } from "./itemModel";
import type { Choice } from "./QuestionEditor";

interface Props {
  row: TaskRow;
  index: number;
  count: number;
  /** Groups by id. */
  groups: readonly Choice[];
  onChange: (row: TaskRow) => void;
  onMove: (delta: -1 | 1) => void;
  onRemove: () => void;
}

/** One task of a catalog item: what to do, and who does it. */
export function TaskEditor({ row, index, count, groups, onChange, onMove, onRemove }: Props) {
  const id = useId();
  const name = `task ${index + 1}`;
  return (
    <li className="grid gap-3 rounded-md border border-border bg-muted/30 p-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="text-sm font-medium">Task {index + 1}</span>
        <div className="flex gap-1">
          <Button type="button" variant="ghost" size="sm" aria-label={`Move ${name} up`} disabled={index === 0} onClick={() => onMove(-1)}>
            ↑
          </Button>
          <Button type="button" variant="ghost" size="sm" aria-label={`Move ${name} down`} disabled={index === count - 1} onClick={() => onMove(1)}>
            ↓
          </Button>
          <Button type="button" variant="ghost" size="sm" aria-label={`Remove ${name}`} onClick={onRemove}>
            Remove
          </Button>
        </div>
      </div>
      <div className="grid gap-3 sm:grid-cols-3">
        <div className="grid gap-1.5 sm:col-span-2">
          <Label htmlFor={`${id}-title`}>What has to be done</Label>
          <Input id={`${id}-title`} value={row.title} maxLength={itemLimits.taskTitle} onChange={(e) => onChange({ ...row, title: e.target.value })} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-group`}>Done by</Label>
          <Select id={`${id}-group`} value={row.assignmentGroupId} onChange={(e) => onChange({ ...row, assignmentGroupId: e.target.value })}>
            <option value="">The item&apos;s assignment group</option>
            {row.assignmentGroupId !== "" && !groups.some((g) => g.key === row.assignmentGroupId) && <option value={row.assignmentGroupId}>Unknown group</option>}
            {groups.map((g) => (
              <option key={g.key} value={g.key}>
                {g.label}
              </option>
            ))}
          </Select>
        </div>
        <div className="grid gap-1.5 sm:col-span-3">
          <Label htmlFor={`${id}-description`}>Instructions</Label>
          <Textarea id={`${id}-description`} value={row.description} maxLength={itemLimits.description} onChange={(e) => onChange({ ...row, description: e.target.value })} />
        </div>
      </div>
    </li>
  );
}
