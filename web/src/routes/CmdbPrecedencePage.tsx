import { Link } from "@tanstack/react-router";
import { useMemo, useState } from "react";
import { useCiSources, useDeclaredSourcePrecedence, useDeleteSourcePrecedence, useMe, useSetSourcePrecedence, useSourcePrecedence, useTypes, type SourcePrecedence } from "@/api/queries";
import { canManageCmdb, precedenceLimit, sourceLabel } from "@/cmdb/cmdbModel";
import { DeclaredTypes } from "@/cmdb/DeclaredTypes";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { Input, Select } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { HelpLink } from "@/help/HelpLink";
import { PageTitle } from "@/components/ui/PageTitle";
import { confirmAction } from "@/components/ui/confirm";

const selectClass = "w-fit min-w-40";

function ErrorText({ error }: { error: Error | null }) {
  return error ? (
    <p role="alert" className="text-sm text-destructive">
      {error.message}
    </p>
  ) : null;
}

/** Edits one type's own order. Keyed by the loaded order, so a save or reload starts from what the server has. */
function OrderEditor({ typeKey, effective, etag, known, canManage }: { typeKey: string; effective: SourcePrecedence; etag: string | undefined; known: readonly string[] | undefined; canManage: boolean }) {
  const declaredHere = effective.declaredOn === typeKey;
  const [draft, setDraft] = useState<string[]>(() => [...effective.sources]);
  const [clientId, setClientId] = useState("");
  const save = useSetSourcePrecedence(typeKey);
  const remove = useDeleteSourcePrecedence(typeKey);
  const full = draft.length >= precedenceLimit;

  const move = (index: number, by: number) => {
    const next = [...draft];
    [next[index], next[index + by]] = [next[index + by], next[index]];
    setDraft(next);
  };
  const add = (source: string) => {
    if (!draft.includes(source)) setDraft([...draft, source]);
  };

  return (
    <Card className="grid gap-3">
      <div className="flex flex-wrap items-center gap-2">
        <CardTitle>Order</CardTitle>
        {declaredHere ? <Badge tone="success">Declared on this type</Badge> : effective.declaredOn ? <Badge>Inherited from {effective.declaredOn}</Badge> : <Badge>None</Badge>}
      </div>
      <p className="text-sm text-muted-foreground">
        Integrations named here may sync the same item, once the identification rules recognize it. When they disagree about a field, the one higher up wins;
        a lower one still fills in what the others leave empty. Add people to keep their edits from being replaced by the integrations below them.
        Changes apply from each integration&apos;s next sync.
        {!declaredHere && effective.declaredOn ? " Saving here gives this type its own order instead of the inherited one." : ""}
      </p>
      {draft.length === 0 && <p className="text-sm text-muted-foreground">No order: only one integration can sync an item, and its syncs replace people&apos;s edits.</p>}
      <ol className="grid gap-2">
        {draft.map((source, index) => {
          const label = sourceLabel(source);
          return (
            <li key={source} className="flex flex-wrap items-center gap-2 text-sm">
              <span className="w-6 text-muted-foreground">{index + 1}.</span>
              <span className="break-all">{label}</span>
              {source !== "people" && known && !known.includes(label) && <Badge>Hasn&apos;t synced any items</Badge>}
              {canManage && (
                <>
                  <Button size="sm" variant="ghost" disabled={index === 0} onClick={() => move(index, -1)} aria-label={`Move ${label} up`}>
                    ↑
                  </Button>
                  <Button size="sm" variant="ghost" disabled={index === draft.length - 1} onClick={() => move(index, 1)} aria-label={`Move ${label} down`}>
                    ↓
                  </Button>
                  <Button size="sm" variant="ghost" onClick={() => setDraft(draft.filter((s) => s !== source))} aria-label={`Remove ${label}`}>
                    Remove
                  </Button>
                </>
              )}
            </li>
          );
        })}
      </ol>
      {canManage && (
        <>
          <form
            className="flex flex-wrap items-end gap-2"
            onSubmit={(e) => {
              e.preventDefault();
              if (clientId.trim() === "") return;
              add(`client:${clientId.trim()}`);
              setClientId("");
            }}
          >
            <div className="grid gap-1.5">
              <Label htmlFor="precedence-client">Integration (client id)</Label>
              <Input id="precedence-client" list="precedence-clients" value={clientId} maxLength={200} onChange={(e) => setClientId(e.target.value)} />
              <datalist id="precedence-clients">
                {(known ?? []).map((id) => (
                  <option key={id} value={id} />
                ))}
              </datalist>
            </div>
            <Button type="submit" variant="outline" disabled={full}>
              Add integration
            </Button>
            <Button variant="outline" type="button" disabled={full || draft.includes("people")} onClick={() => add("people")}>
              Add people
            </Button>
          </form>
          <div className="flex flex-wrap gap-2">
            <Button disabled={save.isPending} onClick={() => save.mutate({ etag: declaredHere ? etag : undefined, sources: draft })}>
              Save order
            </Button>
            {declaredHere && (
              <Button
                variant="ghost"
                className="ml-auto"
                disabled={remove.isPending}
                onClick={async () => {
                  if (await confirmAction({ title: `Remove ${typeKey}'s own order?`, description: "It then uses its parent types' order, if any.", action: "Use inherited order" })) remove.mutate(etag);
                }}
              >
                Use inherited order
              </Button>
            )}
          </div>
        </>
      )}
      <ErrorText error={save.error} />
      <ErrorText error={remove.error} />
    </Card>
  );
}

/** Source precedence per configuration item type: which integrations may share an item, and whose values win. */
export function CmdbPrecedencePage() {
  const me = useMe();
  const types = useTypes();
  const ciTypes = useMemo(() => (types.data ?? []).filter((t) => t.family === "ConfigurationItem"), [types.data]);
  const [picked, setPicked] = useState("");
  const declared = useDeclaredSourcePrecedence();
  const typeKey = picked || ciTypes[0]?.key || "";
  const order = useSourcePrecedence(typeKey);
  const known = useCiSources();

  return (
    <section className="grid gap-4">
      <div className="flex items-end justify-between gap-4">
        <PageTitle>Source precedence <HelpLink topic="cmdbPrecedence" /></PageTitle>
        <Link to="/cmdb" className="text-sm underline-offset-4 hover:underline">
          Configuration items
        </Link>
      </div>
      <Card className="grid gap-1.5 sm:max-w-sm">
        <Label htmlFor="precedence-type">Type</Label>
        <Select id="precedence-type" className={selectClass} value={typeKey} onChange={(e) => setPicked(e.target.value)}>
          {ciTypes.map((t) => (
            <option key={t.key} value={t.key}>
              {t.name}
            </option>
          ))}
        </Select>
        <p className="text-xs text-muted-foreground">Types derived from this one use its order until they declare their own.</p>
      </Card>
      <DeclaredTypes label="Types with their own order" typeKeys={declared.data?.map((d) => d.typeKey)} types={ciTypes} selected={typeKey} onPick={setPicked} />
      {declared.isError && <ErrorText error={declared.error} />}
      {types.isError && <ErrorText error={types.error} />}
      {order.isError && <ErrorText error={order.error} />}
      {order.data && (
        <OrderEditor
          key={`${typeKey}:${order.data.etag ?? ""}:${order.data.precedence.declaredOn ?? ""}:${JSON.stringify(order.data.precedence.sources)}`}
          typeKey={typeKey}
          effective={order.data.precedence}
          etag={order.data.etag}
          known={known.data}
          canManage={canManageCmdb(me.data)}
        />
      )}
    </section>
  );
}
