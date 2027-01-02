import { useId } from "react";
import { Button } from "@/components/ui/button";
import { Input, Select, Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { itemLimits, type TaskRow } from "./itemModel";
import type { Choice } from "./QuestionEditor";
import { t } from "@/i18n/i18n";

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
  const position = index + 1;
  return (
    <li className="grid gap-3 rounded-md border border-border bg-muted/30 p-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="text-sm font-medium">{t("Task {position}", { position })}</span>
        <div className="flex gap-1">
          <Button type="button" variant="ghost" size="sm" aria-label={t("Move task {position} up", { position })} disabled={index === 0} onClick={() => onMove(-1)}>
            ↑
          </Button>
          <Button type="button" variant="ghost" size="sm" aria-label={t("Move task {position} down", { position })} disabled={index === count - 1} onClick={() => onMove(1)}>
            ↓
          </Button>
          <Button type="button" variant="ghost" size="sm" aria-label={t("Remove task {position}", { position })} onClick={onRemove}>
            {t("Remove")}
          </Button>
        </div>
      </div>
      <div className="grid gap-3 sm:grid-cols-3">
        <div className="grid gap-1.5 sm:col-span-2">
          <Label htmlFor={`${id}-title`}>{t("What has to be done")}</Label>
          <Input id={`${id}-title`} value={row.title} maxLength={itemLimits.taskTitle} onChange={(e) => onChange({ ...row, title: e.target.value })} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-group`}>{t("Done by")}</Label>
          <Select id={`${id}-group`} value={row.assignmentGroupId} onChange={(e) => onChange({ ...row, assignmentGroupId: e.target.value })}>
            <option value="">{t("The item's assignment group")}</option>
            {row.assignmentGroupId !== "" && !groups.some((g) => g.key === row.assignmentGroupId) && <option value={row.assignmentGroupId}>{t("Unknown group")}</option>}
            {groups.map((g) => (
              <option key={g.key} value={g.key}>
                {g.label}
              </option>
            ))}
          </Select>
        </div>
        <div className="grid gap-1.5 sm:col-span-3">
          <Label htmlFor={`${id}-description`}>{t("Instructions")}</Label>
          <Textarea id={`${id}-description`} value={row.description} maxLength={itemLimits.description} onChange={(e) => onChange({ ...row, description: e.target.value })} />
        </div>
      </div>
    </li>
  );
}
