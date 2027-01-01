import { useId } from "react";
import type { CatalogQuestionType } from "@/api/catalog";
import { Button } from "@/components/ui/button";
import { Input, Select, Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { hasOptions, itemLimits, knownAnswers, questionTypes, rowKey, type QuestionRow } from "./itemModel";

export interface Choice {
  key: string;
  label: string;
}

interface Props {
  row: QuestionRow;
  index: number;
  count: number;
  /** The questions above this one, which it may depend on. */
  above: readonly QuestionRow[];
  lists: readonly Choice[];
  onChange: (row: QuestionRow) => void;
  onMove: (delta: -1 | 1) => void;
  onRemove: () => void;
}

function ShowWhenEditor({ row, above, onChange }: Pick<Props, "row" | "above" | "onChange">) {
  const id = useId();
  const sources = above.filter((r) => r.type === "YesNo" || hasOptions(r.type));
  const source = sources.find((r) => r.id === row.dependsOn);
  if (sources.length === 0 && row.dependsOn === null) return null;
  const known = source && knownAnswers(source);

  return (
    <div className="grid gap-2 sm:col-span-3 sm:grid-cols-3">
      <div className="grid gap-1.5">
        <Label htmlFor={`${id}-on`}>Show it</Label>
        <Select id={`${id}-on`} value={row.dependsOn ?? ""} onChange={(e) => onChange({ ...row, dependsOn: e.target.value === "" ? null : Number(e.target.value), anyOf: [] })}>
          <option value="">Always</option>
          {row.dependsOn !== null && !source && <option value={row.dependsOn}>A question that is no longer above</option>}
          {sources.map((s) => (
            <option key={s.id} value={s.id}>
              Depending on: {s.label || rowKey(s)}
            </option>
          ))}
        </Select>
      </div>
      {source && (
        <fieldset className="grid gap-1.5 sm:col-span-2">
          <legend className="mb-1.5 text-sm font-semibold text-label">When the answer is any of</legend>
          {known ? (
            <div className="flex flex-wrap gap-x-4 gap-y-1">
              {known.map((k) => (
                <label key={k.value} className="flex items-center gap-2 text-sm">
                  <input
                    type="checkbox"
                    checked={row.anyOf.includes(k.value)}
                    onChange={(e) => onChange({ ...row, anyOf: e.target.checked ? [...row.anyOf, k.value] : row.anyOf.filter((v) => v !== k.value) })}
                  />
                  {k.label}
                </label>
              ))}
            </div>
          ) : (
            <Input
              aria-label="Value keys, separated by commas"
              className="font-mono"
              placeholder="Value keys, separated by commas"
              defaultValue={row.anyOf.join(", ")}
              onChange={(e) => onChange({ ...row, anyOf: e.target.value.split(",").map((v) => v.trim()).filter(Boolean) })}
            />
          )}
        </fieldset>
      )}
    </div>
  );
}

/** One question of a catalog item. */
export function QuestionEditor({ row, index, count, above, lists, onChange, onMove, onRemove }: Props) {
  const id = useId();
  const position = index + 1;
  return (
    <li className="grid gap-3 rounded-md border p-3">
      <div className="flex items-center justify-between gap-2">
        <span className="text-sm font-medium">Question {position}</span>
        <div className="flex gap-1">
          <Button type="button" size="sm" variant="ghost" disabled={index === 0} onClick={() => onMove(-1)} aria-label={`Move question ${position} up`}>
            ↑
          </Button>
          <Button type="button" size="sm" variant="ghost" disabled={index === count - 1} onClick={() => onMove(1)} aria-label={`Move question ${position} down`}>
            ↓
          </Button>
          <Button type="button" size="sm" variant="ghost" onClick={onRemove} aria-label={`Remove question ${position}`}>
            Remove
          </Button>
        </div>
      </div>
      <div className="grid gap-3 sm:grid-cols-3">
        <div className="grid gap-1.5 sm:col-span-2">
          <Label htmlFor={`${id}-label`}>Question</Label>
          <Input id={`${id}-label`} value={row.label} maxLength={itemLimits.label} placeholder="Which model?" onChange={(e) => onChange({ ...row, label: e.target.value })} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-key`}>Key</Label>
          <Input id={`${id}-key`} value={rowKey(row)} className="font-mono" onChange={(e) => onChange({ ...row, key: e.target.value, keyFixed: true })} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-type`}>Answer</Label>
          <Select id={`${id}-type`} value={row.type} onChange={(e) => onChange({ ...row, type: e.target.value as CatalogQuestionType })}>
            {questionTypes.map((t) => (
              <option key={t.value} value={t.value}>
                {t.label}
              </option>
            ))}
          </Select>
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-help`}>Help text</Label>
          <Input id={`${id}-help`} value={row.help} maxLength={itemLimits.help} onChange={(e) => onChange({ ...row, help: e.target.value })} />
        </div>
        <label className="flex items-center gap-2 self-end pb-2 text-sm">
          <input type="checkbox" checked={row.required} onChange={(e) => onChange({ ...row, required: e.target.checked })} />
          Required
        </label>
        {hasOptions(row.type) && (
          <>
            <div className="grid gap-1.5">
              <Label htmlFor={`${id}-list`}>Options from</Label>
              <Select id={`${id}-list`} value={row.listKey} onChange={(e) => onChange({ ...row, listKey: e.target.value })}>
                <option value="">Typed here</option>
                {row.listKey !== "" && !lists.some((l) => l.key === row.listKey) && <option value={row.listKey}>{row.listKey}</option>}
                {lists.map((l) => (
                  <option key={l.key} value={l.key}>
                    List: {l.label}
                  </option>
                ))}
              </Select>
            </div>
            {row.listKey === "" && (
              <div className="grid gap-1.5 sm:col-span-2">
                <Label htmlFor={`${id}-options`}>Options, one per line</Label>
                <Textarea id={`${id}-options`} value={row.options} onChange={(e) => onChange({ ...row, options: e.target.value })} />
              </div>
            )}
          </>
        )}
        <ShowWhenEditor row={row} above={above} onChange={onChange} />
      </div>
    </li>
  );
}
