import { FileText, List } from "lucide-react";
import { FormActions } from "@/forms/FormActions";
import { FormSection } from "@/forms/FormSection";
import { useId, useState, type FormEvent } from "react";
import type { SaveValueList, ValueList } from "@/api/configuration";
import { keyFromLabel } from "@/catalog/itemModel";
import { Button } from "@/components/ui/button";
import { Input, Select, Textarea } from "@/components/ui/input";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { FieldError } from "@/forms/FieldError";
import { FormRow } from "@/forms/FormRow";
import { invalidProps } from "@/forms/invalidProps";
import { stateCategories } from "@/routes/filters";
import { isKey, keyRule } from "./keys";
import { buildList, listLimits, move, newRow, rowKey, toRows, type StateCategory, type ValueRow } from "./listModel";

interface Props {
  existing?: ValueList;
  /** The list this one's values belong under (a subcategory's categories), when it depends on one. */
  parent?: ValueList;
  submitting: boolean;
  /** Messages by the server's paths (`name`, `items[2].label`). */
  serverErrors: Readonly<Record<string, string>>;
  onSubmit: (key: string, list: SaveValueList) => void;
}

/** Edits a value list. Saved values keep their key and can only be retired, because records may hold them. */
export function ValueListForm({ existing, parent, submitting, serverErrors, onSubmit }: Props) {
  const id = useId();
  const [name, setName] = useState(existing?.name ?? "");
  const [typedKey, setTypedKey] = useState<string>();
  const [description, setDescription] = useState(existing?.description ?? "");
  const [rows, setRows] = useState<ValueRow[]>(() => (existing ? toRows(existing) : [newRow([])]));
  const [isStatusList, setIsStatusList] = useState(existing?.values.some((v) => v.stateCategory) ?? false);
  const [attempted, setAttempted] = useState(false);

  const usedByLifecycle = existing?.usedBy.some((u) => u.startsWith("lifecycle of ")) ?? false;
  const key = existing?.key ?? typedKey ?? keyFromLabel(name);
  const built = buildList({ name, description, rows, isStatusList });
  const keyError = isKey(key) ? undefined : keyRule;
  const messages: Readonly<Record<string, string>> = attempted && "errors" in built ? built.errors : serverErrors;
  const keyMessage = attempted && keyError ? keyError : serverErrors.key;

  const update = (rowId: number, change: Partial<ValueRow>) => setRows((current) => current.map((r) => (r.id === rowId ? { ...r, ...change } : r)));

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setAttempted(true);
    if ("list" in built && !keyError) onSubmit(key, built.list);
  };

  return (
    <form className="grid gap-4" noValidate onSubmit={submit}>
      <FormSection title="Basics" icon={FileText} className="sm:grid-cols-2">
        <FormRow id={`${id}-name`} label="Name" required message={messages.name}>
          <Input id={`${id}-name`} value={name} maxLength={listLimits.name} {...invalidProps(`${id}-name`, messages.name)} onChange={(e) => setName(e.target.value)} />
        </FormRow>
        <FormRow id={`${id}-key`} label="Key" required hint={existing ? undefined : "Fields refer to the list by this key."} message={keyMessage}>
          <Input id={`${id}-key`} value={key} disabled={existing !== undefined} className="font-mono" {...invalidProps(`${id}-key`, keyMessage)} onChange={(e) => setTypedKey(e.target.value)} />
        </FormRow>
        <div className="sm:col-span-2">
          <FormRow id={`${id}-description`} label="Description" message={messages.description}>
            <Textarea
              id={`${id}-description`}
              className="min-h-16"
              maxLength={listLimits.description}
              value={description}
              {...invalidProps(`${id}-description`, messages.description)}
              onChange={(e) => setDescription(e.target.value)}
            />
          </FormRow>
        </div>
      </FormSection>

      <label className="flex items-center gap-2 text-sm">
        <input type="checkbox" checked={isStatusList} disabled={usedByLifecycle} onChange={(e) => setIsStatusList(e.target.checked)} />
        These values are statuses, for use in a lifecycle
      </label>

      <FormSection title="Values" icon={List}>
        <p className="text-xs text-muted-foreground">
          Forms offer them in this order. A value&apos;s key is stored on records, so it&apos;s permanent once saved: rename a value by changing its label, and retire one you no longer want by
          unticking Active.
        </p>
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Label</TableHead>
              <TableHead>Key</TableHead>
              {parent && <TableHead>Belongs to</TableHead>}
              {isStatusList && <TableHead>State</TableHead>}
              <TableHead>Active</TableHead>
              <TableHead>
                <span className="sr-only">Order and removal</span>
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {rows.map((row, i) => {
              const n = i + 1;
              const at = `${id}-${row.id}`;
              const labelError = messages[`items[${i}].label`];
              const valueKeyError = messages[`items[${i}].key`];
              const stateError = messages[`items[${i}].stateCategory`];
              const parentError = messages[`items[${i}].parentKey`];
              return (
                <TableRow key={row.id}>
                  <TableCell className="min-w-44 align-top">
                    <Input
                      aria-label={`Value ${n} label`}
                      value={row.label}
                      maxLength={listLimits.label}
                      {...invalidProps(`${at}-label`, labelError)}
                      onChange={(e) => update(row.id, { label: e.target.value })}
                    />
                    <FieldError id={`${at}-label`} message={labelError} />
                  </TableCell>
                  <TableCell className="min-w-40 align-top">
                    {row.saved ? (
                      <span className="inline-block py-2 font-mono text-xs">{row.key}</span>
                    ) : (
                      <Input
                        aria-label={`Value ${n} key`}
                        className="font-mono"
                        value={rowKey(row)}
                        {...invalidProps(`${at}-key`, valueKeyError)}
                        onChange={(e) => update(row.id, { key: e.target.value, keyFixed: true })}
                      />
                    )}
                    <FieldError id={`${at}-key`} message={valueKeyError} />
                  </TableCell>
                  {parent && (
                    <TableCell className="min-w-40 align-top">
                      <Select
                        aria-label={`Value ${n} belongs to`}
                        value={row.parentKey ?? ""}
                        {...invalidProps(`${at}-parent`, parentError)}
                        onChange={(e) => update(row.id, { parentKey: e.target.value || null })}
                      >
                        <option value="">Any</option>
                        {row.parentKey && !parent.values.some((v) => v.key === row.parentKey) && <option value={row.parentKey}>{row.parentKey} (no longer exists)</option>}
                        {parent.values.map((v) => (
                          <option key={v.key} value={v.key}>
                            {v.isActive ? v.label : `${v.label} (retired)`}
                          </option>
                        ))}
                      </Select>
                      <FieldError id={`${at}-parent`} message={parentError} />
                    </TableCell>
                  )}
                  {isStatusList && (
                    <TableCell className="min-w-32 align-top">
                      <Select
                        aria-label={`Value ${n} state`}
                        value={row.stateCategory ?? ""}
                        disabled={usedByLifecycle && row.saved}
                        {...invalidProps(`${at}-state`, stateError)}
                        onChange={(e) => update(row.id, { stateCategory: (e.target.value || null) as StateCategory | null })}
                      >
                        <option value="">Choose…</option>
                        {stateCategories.map((c) => (
                          <option key={c} value={c}>
                            {c}
                          </option>
                        ))}
                      </Select>
                      <FieldError id={`${at}-state`} message={stateError} />
                    </TableCell>
                  )}
                  <TableCell className="align-top">
                    <input type="checkbox" className="mt-2.5" aria-label={`Value ${n} active`} checked={row.isActive} onChange={(e) => update(row.id, { isActive: e.target.checked })} />
                  </TableCell>
                  <TableCell className="text-right align-top whitespace-nowrap">
                    <Button size="sm" variant="ghost" disabled={i === 0} aria-label={`Move value ${n} up`} onClick={() => setRows(move(rows, i, -1))}>
                      ↑
                    </Button>
                    <Button size="sm" variant="ghost" disabled={i === rows.length - 1} aria-label={`Move value ${n} down`} onClick={() => setRows(move(rows, i, 1))}>
                      ↓
                    </Button>
                    {!row.saved && (
                      <Button size="sm" variant="ghost" aria-label={`Remove value ${n}`} onClick={() => setRows(rows.filter((r) => r.id !== row.id))}>
                        Remove
                      </Button>
                    )}
                  </TableCell>
                </TableRow>
              );
            })}
          </TableBody>
        </Table>
        {usedByLifecycle && isStatusList && (
          <p className="text-xs text-muted-foreground">A lifecycle uses these statuses, so a saved status keeps its state. To change it, add a new status and retire the old one.</p>
        )}
        {messages.items && (
          <p role="alert" className="text-sm text-destructive">
            {messages.items}
          </p>
        )}
        <div>
          <Button size="sm" variant="outline" disabled={rows.length >= listLimits.values} onClick={() => setRows([...rows, newRow(rows)])}>
            Add value
          </Button>
        </div>
      </FormSection>

      <FormActions>
        <Button type="submit" disabled={submitting}>
          {submitting ? "Saving…" : existing ? "Save list" : "Create list"}
        </Button>
      </FormActions>
    </form>
  );
}
