import { useId, useState } from "react";
import { useType } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Select, Textarea } from "@/components/ui/input";
import { editableFields } from "@/workItems/fieldCatalog";
import { canEditValue, fromRows, incompleteRow, toRows, withRowValue, type PatchRow } from "./patchRows";
import { PatchValueInput } from "./PatchValueInput";
import { parsePatch } from "./workItemCommandModel";

interface PatchBuilderProps {
  typeKey: string;
  /** The patch as JSON text, which is what's saved whichever way it's edited. */
  text: string;
  /** `incomplete` says which field still needs a value, so a half-made row isn't silently left out. */
  onChange: (text: string, incomplete: string | null) => void;
}

const format = (patch: Record<string, unknown>) => JSON.stringify(patch, null, 2);

/**
 * Chooses the fields a command sets and their values by name, or edits the same patch as JSON. Values the builder has
 * no input for (a field of a derived type, say) stay as they are, so switching between the two never loses anything.
 */
export function PatchBuilder({ typeKey, text, onChange }: PatchBuilderProps) {
  const id = useId();
  const type = useType(typeKey);
  const fields = type.data ? editableFields(type.data) : [];
  const parsed = parsePatch(text, { hasNote: true });
  const [mode, setMode] = useState<"visual" | "json">("error" in parsed ? "json" : "visual");
  const [rows, setRows] = useState<PatchRow[]>(() => ("error" in parsed ? [] : toRows(parsed.patch)));

  const update = (next: PatchRow[]) => {
    setRows(next);
    const waiting = incompleteRow(next);
    onChange(format(fromRows(next)), waiting ? (fields.find((f) => f.path === waiting.path)?.label ?? waiting.path) : null);
  };

  const showJson = () => {
    // Rows without a value have nothing to show as JSON, so they end here.
    onChange(text, null);
    setMode("json");
  };
  const showVisual = () => {
    if ("error" in parsed) return;
    setRows(toRows(parsed.patch));
    setMode("visual");
  };

  if (mode === "json") {
    return (
      <div className="grid gap-1.5 text-sm">
        <label htmlFor={`${id}-json`}>Fields to set (JSON merge patch)</label>
        <Textarea id={`${id}-json`} aria-describedby={`${id}-hint`} className="min-h-28 font-mono" value={text} onChange={(e) => onChange(e.target.value, null)} />
        <p id={`${id}-hint`} className="text-xs text-muted-foreground">
          Any work item field except title and description, such as status, priority, assignmentGroupId, category or ext. Use null to clear a field. Values are checked when
          someone runs the command, against that item.
        </p>
        <div className="flex flex-wrap items-center gap-3">
          <Button variant="outline" size="sm" disabled={"error" in parsed} onClick={showVisual}>
            Use the builder
          </Button>
          {"error" in parsed && <span className="text-xs text-muted-foreground">{parsed.error}</span>}
        </div>
      </div>
    );
  }

  const unused = fields.filter((f) => !rows.some((r) => r.path === f.path));
  return (
    <fieldset className="grid gap-2 text-sm">
      <legend className="mb-1.5">Fields to set</legend>
      {type.isError && (
        <p role="alert" className="text-destructive">
          {type.error.message}
        </p>
      )}
      {rows.length === 0 && <p className="text-muted-foreground">No fields yet. A command can also just offer a note.</p>}
      {rows.length > 0 && (
        <ul className="grid gap-2">
          {rows.map((row) => {
            const field = fields.find((f) => f.path === row.path);
            const label = field?.label ?? row.path;
            const inputId = `${id}-${row.path}`;
            return (
              <li key={row.path} className="grid items-start gap-2 rounded-md border p-2 sm:grid-cols-[12rem_1fr_auto]">
                <span className="py-2 font-medium">{label}</span>
                {field && canEditValue(field, row.value) ? (
                  <div className="grid gap-1.5">
                    {row.value === null ? (
                      <span className="py-2 text-muted-foreground">Cleared</span>
                    ) : (
                      <PatchValueInput
                        field={field}
                        id={inputId}
                        value={row.value}
                        parentValue={rows.find((r) => r.path === field.parentPath)?.value}
                        onChange={(value) => update(withRowValue(fields, rows, row.path, value))}
                      />
                    )}
                    {field.clearable && (
                      <label className="flex items-center gap-2 text-xs">
                        <input
                          type="checkbox"
                          aria-label={`Clear ${label}`}
                          checked={row.value === null}
                          onChange={(e) => update(withRowValue(fields, rows, row.path, e.target.checked ? null : undefined))}
                        />
                        Clear this field
                      </label>
                    )}
                  </div>
                ) : (
                  <div className="grid gap-1">
                    <code className="py-2 font-mono text-xs break-all">{JSON.stringify(row.value)}</code>
                    {!type.isPending && <span className="text-xs text-muted-foreground">Kept as it is. Edit it as JSON.</span>}
                  </div>
                )}
                <Button variant="ghost" size="sm" aria-label={`Remove ${label}`} onClick={() => update(rows.filter((r) => r.path !== row.path))}>
                  Remove
                </Button>
              </li>
            );
          })}
        </ul>
      )}
      <div className="flex flex-wrap items-center gap-2">
        <Select
          aria-label="Add a field"
          className="w-56"
          value=""
          disabled={unused.length === 0}
          onChange={(e) => {
            if (e.target.value !== "") update([...rows, { path: e.target.value, value: undefined }]);
          }}
        >
          <option value="">{type.isPending ? "Loading fields…" : "Add a field…"}</option>
          {unused.map((f) => (
            <option key={f.path} value={f.path}>
              {f.label}
            </option>
          ))}
        </Select>
        <Button variant="ghost" size="sm" onClick={showJson}>
          Edit as JSON
        </Button>
      </div>
      <p className="text-xs text-muted-foreground">Values are checked when someone runs the command, against that item.</p>
    </fieldset>
  );
}
