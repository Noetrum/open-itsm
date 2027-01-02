import { Link } from "@tanstack/react-router";
import { useMemo, useState } from "react";
import { useDeclaredIdentificationRules, useDeleteIdentificationRules, useIdentificationRules, useMe, useSetIdentificationRules, useType, useTypes, type IdentificationRules } from "@/api/queries";
import { canManageCmdb, checkIdentificationRules, identificationLimits } from "@/cmdb/cmdbModel";
import { DeclaredTypes } from "@/cmdb/DeclaredTypes";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { Label } from "@/components/ui/label";
import { HelpLink } from "@/help/HelpLink";
import { PageTitle } from "@/components/ui/PageTitle";
import { Select } from "@/components/ui/input";
import { confirmAction } from "@/components/ui/confirm";

/** Field types the server accepts in rules: values that single out one item. */
const identifyingFieldTypes = new Set(["Text", "WholeNumber", "Number", "Choice", "Reference"]);

const selectClass = "w-fit min-w-40";

interface FieldOption {
  key: string;
  label: string;
}

function ErrorText({ error }: { error: Error | null }) {
  return error ? (
    <p role="alert" className="text-sm text-destructive">
      {error.message}
    </p>
  ) : null;
}

/** Edits one type's own rules. Keyed by the loaded rules, so a save or reload starts from what the server has. */
function RulesEditor({ typeKey, effective, etag, fields, canManage }: { typeKey: string; effective: IdentificationRules; etag: string | undefined; fields: FieldOption[]; canManage: boolean }) {
  const declaredHere = effective.declaredOn === typeKey;
  const [draft, setDraft] = useState<string[][]>(() => effective.rules.map((r) => [...r]));
  const [problem, setProblem] = useState<string | null>(null);
  const save = useSetIdentificationRules(typeKey);
  const remove = useDeleteIdentificationRules(typeKey);
  const labels = new Map(fields.map((f) => [f.key, f.label]));

  const change = (index: number, next: string[]) => setDraft(draft.map((rule, i) => (i === index ? next : rule)));
  const move = (index: number, by: number) => {
    const next = [...draft];
    [next[index], next[index + by]] = [next[index + by], next[index]];
    setDraft(next);
  };
  const submit = () => {
    const rules = draft.map((rule) => rule.filter((f) => f !== ""));
    const error = checkIdentificationRules(rules);
    setProblem(error);
    if (error === null) save.mutate({ etag: declaredHere ? etag : undefined, rules });
  };

  return (
    <Card className="grid gap-3">
      <div className="flex flex-wrap items-center gap-2">
        <CardTitle>Rules</CardTitle>
        {declaredHere ? <Badge tone="success">Declared on this type</Badge> : effective.declaredOn ? <Badge>Inherited from {effective.declaredOn}</Badge> : <Badge>None</Badge>}
      </div>
      <p className="text-sm text-muted-foreground">
        When a sync sends an item it hasn&apos;t linked yet, each rule is tried in order. A rule applies when the sync sends every one of its fields, and
        matches the one item of the same type with those values (text and names ignoring case and surrounding spaces). An unlinked item it matches is linked to the sync instead of a duplicate
        being created; several matches, or an item another sync owns, refuse the item.
        {!declaredHere && effective.declaredOn ? " Saving here gives this type its own rules instead of the inherited ones." : ""}
      </p>
      {draft.length === 0 && <p className="text-sm text-muted-foreground">No rules: syncs always create new items.</p>}
      <ol className="grid gap-2">
        {draft.map((rule, index) => (
          // Rules are positional; the index is their identity while editing.
          <li key={index} className="flex flex-wrap items-center gap-2 text-sm">
            <span className="w-14 text-muted-foreground">Rule {index + 1}</span>
            {canManage ? (
              <>
                {Array.from({ length: identificationLimits.fieldsPerRule }, (_, slot) => (
                  <Select
                    key={slot}
                    aria-label={`Rule ${index + 1} field ${slot + 1}`}
                    className={selectClass}
                    value={rule[slot] ?? ""}
                    onChange={(e) => {
                      const next = [...rule];
                      next[slot] = e.target.value;
                      change(index, next);
                    }}
                  >
                    <option value="">{slot === 0 ? "Choose a field" : "(none)"}</option>
                    {fields.map((f) => (
                      <option key={f.key} value={f.key}>
                        {f.label}
                      </option>
                    ))}
                  </Select>
                ))}
                <Button size="sm" variant="ghost" disabled={index === 0} onClick={() => move(index, -1)} aria-label={`Move rule ${index + 1} up`}>
                  ↑
                </Button>
                <Button size="sm" variant="ghost" disabled={index === draft.length - 1} onClick={() => move(index, 1)} aria-label={`Move rule ${index + 1} down`}>
                  ↓
                </Button>
                <Button size="sm" variant="ghost" onClick={() => setDraft(draft.filter((_, i) => i !== index))}>
                  Remove
                </Button>
              </>
            ) : (
              <span>{rule.map((f) => labels.get(f) ?? f).join(" + ")}</span>
            )}
          </li>
        ))}
      </ol>
      {canManage && (
        <div className="flex flex-wrap gap-2">
          <Button variant="outline" disabled={draft.length >= identificationLimits.rules} onClick={() => setDraft([...draft, [""]])}>
            Add rule
          </Button>
          <Button disabled={save.isPending} onClick={submit}>
            Save rules
          </Button>
          {declaredHere && (
            <Button
              variant="ghost"
              className="ml-auto"
              disabled={remove.isPending}
              onClick={async () => {
                if (await confirmAction({ title: `Remove ${typeKey}'s own rules?`, description: "It then uses its parent types' rules, if any.", action: "Use inherited rules" })) remove.mutate(etag);
              }}
            >
              Use inherited rules
            </Button>
          )}
        </div>
      )}
      {problem && (
        <p role="alert" className="text-sm text-destructive">
          {problem}
        </p>
      )}
      <ErrorText error={save.error} />
      <ErrorText error={remove.error} />
    </Card>
  );
}

/** Identification rules per configuration item type: how syncs recognize items people made or imported (reconciliation). */
export function CmdbIdentificationPage() {
  const me = useMe();
  const types = useTypes();
  const ciTypes = useMemo(() => (types.data ?? []).filter((t) => t.family === "ConfigurationItem"), [types.data]);
  const [picked, setPicked] = useState("");
  const declared = useDeclaredIdentificationRules();
  const typeKey = picked || ciTypes[0]?.key || "";
  const type = useType(typeKey);
  const rules = useIdentificationRules(typeKey);
  const fields: FieldOption[] = useMemo(
    () => [
      { key: "name", label: "Name" },
      ...(type.data?.fields ?? []).filter((f) => identifyingFieldTypes.has(f.type) && f.key !== "name").map((f) => ({ key: f.key, label: f.label })),
    ],
    [type.data],
  );

  return (
    <section className="grid gap-4">
      <div className="flex items-end justify-between gap-4">
        <PageTitle>Identification rules <HelpLink topic="cmdbIdentification" /></PageTitle>
        <Link to="/cmdb" className="text-sm underline-offset-4 hover:underline">
          Configuration items
        </Link>
      </div>
      <Card className="grid gap-1.5 sm:max-w-sm">
        <Label htmlFor="identification-type">Type</Label>
        <Select id="identification-type" className={selectClass} value={typeKey} onChange={(e) => setPicked(e.target.value)}>
          {ciTypes.map((t) => (
            <option key={t.key} value={t.key}>
              {t.name}
            </option>
          ))}
        </Select>
        <p className="text-xs text-muted-foreground">Types derived from this one use its rules until they declare their own.</p>
      </Card>
      <DeclaredTypes label="Types with their own rules" typeKeys={declared.data?.map((d) => d.typeKey)} types={ciTypes} selected={typeKey} onPick={setPicked} />
      {declared.isError && <ErrorText error={declared.error} />}
      {types.isError && <ErrorText error={types.error} />}
      {rules.isError && <ErrorText error={rules.error} />}
      {type.isError && <ErrorText error={type.error} />}
      {rules.data && type.data && (
        <RulesEditor
          key={`${typeKey}:${rules.data.etag ?? ""}:${rules.data.rules.declaredOn ?? ""}:${JSON.stringify(rules.data.rules.rules)}`}
          typeKey={typeKey}
          effective={rules.data.rules}
          etag={rules.data.etag}
          fields={fields}
          canManage={canManageCmdb(me.data)}
        />
      )}
    </section>
  );
}
