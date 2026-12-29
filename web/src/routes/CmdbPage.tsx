import { Link, useNavigate } from "@tanstack/react-router";
import { useMemo, useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import {
  useAddRelationship,
  useConfigurationItem,
  useConfigurationItems,
  useCreateConfigurationItem,
  useItemWorkItems,
  useMe,
  useMyCiCommands,
  useRelationships,
  useRemoveRelationship,
  useType,
  useTypes,
  useUnlinkConfigurationItem,
  useUpdateConfigurationItem,
  type CiListQuery,
  type ConfigurationItem,
  type RelationshipKind,
} from "@/api/queries";
import { CiBulkCommands } from "@/cmdb/CiBulkCommands";
import { CiCommands } from "@/cmdb/CiCommands";
import { CiForm } from "@/cmdb/CiForm";
import { ciStatuses, staleOptions, toAdvanced, type CiListSearch } from "@/cmdb/ciListSearch";
import { CiPicker } from "@/cmdb/CiPicker";
import { CiTable } from "@/cmdb/CiTable";
import { canManageCmdb, relationshipKinds, relationshipPhrase, sourceLabel } from "@/cmdb/cmdbModel";
import { extensionDisplay } from "@/forms/extensionDisplay";
import { ExtensionValue } from "@/forms/ExtensionValue";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { useResetKey } from "@/lib/useResetKey";
import { QueryBuilder } from "@/search/QueryBuilder";
import { SearchBox } from "@/workItems/SearchBox";

const linkButton = "inline-flex h-9 items-center rounded-md bg-primary px-4 text-sm font-medium text-primary-foreground";
const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium" });

function useCiTypes() {
  const types = useTypes();
  return useMemo(() => (types.data ?? []).filter((t) => t.family === "ConfigurationItem"), [types.data]);
}

function generalError(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : undefined;
  if (error.status === 412) return "Someone else changed this item. Reload it to see their changes, then try again.";
  return Object.keys(fieldErrors(error)).length === 0 ? error.message : undefined;
}

interface CmdbPageProps {
  /** The list as the page's address describes it. */
  search: CiListSearch;
  onSearchChange: (search: CiListSearch) => void;
}

export function CmdbPage({ search, onSearchChange }: CmdbPageProps) {
  const me = useMe();
  const allTypes = useTypes();
  const types = useCiTypes();
  const { q = "", type, status, notSeen, expiring = false, filter } = search;
  const [builderKey, expectFilter] = useResetKey(filter ?? "");
  const [searchKey, expectSearch] = useResetKey(q);
  const [builderOpen, setBuilderOpen] = useState(false);
  const advanced = builderOpen || filter !== undefined;
  const query: CiListQuery = { q, type, status, notSeenForDays: notSeen, expiring, filter };
  const items = useConfigurationItems(query);

  function change(patch: Partial<CiListSearch>) {
    // Absent rather than empty, so the address stays short.
    onSearchChange(Object.fromEntries(Object.entries({ ...search, ...patch }).filter(([, value]) => value !== undefined && value !== "")));
  }

  function runFilter(text: string) {
    const wanted = text === "true" ? undefined : text;
    expectFilter(wanted ?? "");
    setBuilderOpen(true);
    change({ filter: wanted });
  }

  function toggleAdvanced() {
    if (advanced) {
      setBuilderOpen(false);
      change({ filter: undefined });
      return;
    }
    // The simple filters become conditions, so the list stays the same.
    const started = toAdvanced(search, allTypes.data ?? []);
    setBuilderOpen(true);
    change({ filter: started === "true" ? undefined : started, type: undefined, status: undefined, notSeen: undefined });
  }

  const rows = items.data?.pages.flatMap((p) => p.items) ?? [];
  const canManage = canManageCmdb(me.data);
  const commands = useMyCiCommands({ enabled: canManage });
  const canRunCommands = canManage && (commands.data?.length ?? 0) > 0;
  // Ticks and an open command belong to the search they were made on: another one must not inherit them.
  const listKey = JSON.stringify(query);
  const [ticks, setTicks] = useState<{ on: string; ids: ReadonlySet<string> }>({ on: "", ids: new Set() });
  const tickedIds = ticks.on === listKey ? ticks.ids : new Set<string>();
  const ticked = rows.filter((row) => tickedIds.has(row.id)).map((row) => row.id);
  const [commandOpenOn, setCommandOpenOn] = useState<string | null>(null);
  const commandOpen = canRunCommands && commandOpenOn === listKey;

  return (
    <section className="grid gap-4">
      <div className="flex items-end justify-between gap-4">
        <h1 className="text-xl font-semibold">Configuration items</h1>
        {canManage && (
          <div className="flex flex-wrap gap-2">
            {canRunCommands && (
              <Button variant="outline" aria-expanded={commandOpen} onClick={() => setCommandOpenOn(commandOpen ? null : listKey)}>
                Run a command{ticked.length > 0 && ` (${ticked.length} ticked)`}
              </Button>
            )}
            <Link to="/cmdb/import" className="inline-flex h-9 items-center rounded-md border px-4 text-sm font-medium">
              Import CSV
            </Link>
            <Link to="/cmdb/identification" className="inline-flex h-9 items-center rounded-md border px-4 text-sm font-medium">
              Identification rules
            </Link>
            <Link to="/cmdb/precedence" className="inline-flex h-9 items-center rounded-md border px-4 text-sm font-medium">
              Source precedence
            </Link>
            <Link to="/cmdb/new" className={linkButton}>
              New item
            </Link>
          </div>
        )}
      </div>
      <div className="flex flex-wrap items-end gap-4">
        <SearchBox
          key={searchKey}
          id="cmdb-search"
          initial={q}
          onSearch={(text) => {
            expectSearch(text);
            change({ q: text });
          }}
          placeholder="Name or description"
        />
        {!advanced && (
          <>
            <label className="grid gap-1.5 text-sm">
              Type
              <select className="h-9 rounded-md border bg-background px-2" value={type ?? ""} onChange={(e) => change({ type: e.target.value })}>
                <option value="">Any</option>
                {types.map((t) => (
                  <option key={t.key} value={t.key}>
                    {t.name}
                  </option>
                ))}
              </select>
            </label>
            <label className="grid gap-1.5 text-sm">
              Status
              <select className="h-9 rounded-md border bg-background px-2" value={status ?? ""} onChange={(e) => change({ status: ciStatuses.find((s) => s === e.target.value) })}>
                <option value="">Any</option>
                {ciStatuses.map((s) => (
                  <option key={s} value={s}>
                    {s}
                  </option>
                ))}
              </select>
            </label>
            <label className="grid gap-1.5 text-sm">
              Last synced
              <select className="h-9 rounded-md border bg-background px-2" value={notSeen ?? ""} onChange={(e) => change({ notSeen: e.target.value === "" ? undefined : Number(e.target.value) })}>
                <option value="">Any</option>
                {staleOptions.map((days) => (
                  <option key={days} value={days}>
                    Not seen for {days} days
                  </option>
                ))}
              </select>
            </label>
          </>
        )}
        <label className="flex h-9 items-center gap-2 text-sm">
          <input type="checkbox" checked={expiring} onChange={(e) => change({ expiring: e.target.checked || undefined })} />
          Expiring soon
        </label>
        <Button variant="outline" aria-expanded={advanced} disabled={!advanced && allTypes.data === undefined} onClick={toggleAdvanced}>
          {advanced ? "Simple filters" : "Advanced search"}
        </Button>
      </div>
      {advanced && (
        <div className="grid gap-3 rounded-lg border p-4">
          <QueryBuilder key={builderKey} family="ConfigurationItem" initial={filter ?? "true"} onSearch={runFilter} />
          <p className="text-xs text-muted-foreground">Going back to the simple filters clears these conditions.</p>
        </div>
      )}
      {commandOpen && (
        <CiBulkCommands
          key={listKey}
          selected={ticked}
          query={query}
          onClearSelection={() => setTicks({ on: listKey, ids: new Set() })}
          onClose={() => setCommandOpenOn(null)}
        />
      )}
      {items.isError ? (
        <p role="alert" className="text-destructive">
          {items.error.message}
        </p>
      ) : items.isPending ? (
        <p role="status" className="text-muted-foreground">Loading…</p>
      ) : rows.length === 0 ? (
        <p className="text-sm text-muted-foreground">No configuration items found.</p>
      ) : (
        <>
          <CiTable items={rows} selection={canRunCommands ? { ids: tickedIds, onChange: (ids) => setTicks({ on: listKey, ids }) } : undefined} />
          {items.hasNextPage && (
            <Button variant="outline" onClick={() => void items.fetchNextPage()} disabled={items.isFetchingNextPage}>
              {items.isFetchingNextPage ? "Loading…" : "Load more"}
            </Button>
          )}
        </>
      )}
    </section>
  );
}

export function NewCiPage() {
  const navigate = useNavigate();
  const types = useCiTypes().filter((t) => !t.isAbstract);
  const create = useCreateConfigurationItem();
  return (
    <section className="mx-auto grid max-w-3xl gap-4">
      <h1 className="text-xl font-semibold">New configuration item</h1>
      {generalError(create.error) && (
        <p role="alert" className="text-sm text-destructive">
          {generalError(create.error)}
        </p>
      )}
      {types.length === 0 ? (
        <p role="status" className="text-muted-foreground">Loading…</p>
      ) : (
        <Card>
          <CiForm
            types={types}
            submitting={create.isPending}
            serverErrors={fieldErrors(create.error)}
            onSubmit={(values) =>
              create.mutate(
                { typeKey: values.typeKey, name: values.name, description: values.description, status: values.status, ownerGroupId: null, ext: values.ext },
                { onSuccess: (item) => void navigate({ to: "/cmdb/$id", params: { id: item.id } }) },
              )
            }
          />
        </Card>
      )}
    </section>
  );
}

function Relationships({ item, canManage }: { item: ConfigurationItem; canManage: boolean }) {
  const relationships = useRelationships(item.id);
  const add = useAddRelationship(item.id);
  const remove = useRemoveRelationship();
  const [kind, setKind] = useState<RelationshipKind>("DependsOn");
  const [adding, setAdding] = useState(false);
  const error = generalError(add.error) ?? generalError(remove.error) ?? Object.values(fieldErrors(add.error))[0];

  return (
    <Card className="grid gap-3">
      <div className="flex items-center justify-between gap-2">
        <h2 className="font-semibold">Relationships</h2>
        {canManage && item.status !== "Retired" && !adding && (
          <Button size="sm" variant="outline" onClick={() => setAdding(true)}>
            Add
          </Button>
        )}
      </div>
      {relationships.isError ? (
        <p role="alert" className="text-sm text-destructive">
          {relationships.error.message}
        </p>
      ) : relationships.isPending ? (
        <p role="status" className="text-sm text-muted-foreground">Loading…</p>
      ) : relationships.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">No relationships.</p>
      ) : (
        <ul className="grid gap-1">
          {relationships.data.map((r) => (
            <li key={r.id} className="flex items-center justify-between gap-2 text-sm">
              <span>
                <span className="text-muted-foreground">{relationshipPhrase(r.kind, r.direction)}</span>{" "}
                <Link to="/cmdb/$id" params={{ id: r.other.id }} className="underline-offset-4 hover:underline">
                  {r.other.name}
                </Link>
              </span>
              {canManage && (
                <Button size="sm" variant="ghost" disabled={remove.isPending} onClick={() => remove.mutate(r.id)}>
                  Remove
                </Button>
              )}
            </li>
          ))}
        </ul>
      )}
      {adding && (
        <div className="grid gap-2">
          <label className="grid gap-1.5 text-sm">
            This item…
            <select className="h-9 w-fit rounded-md border bg-background px-2" value={kind} onChange={(e) => setKind(e.target.value as RelationshipKind)}>
              {relationshipKinds.map((k) => (
                <option key={k} value={k}>
                  {relationshipPhrase(k, "Outgoing")}
                </option>
              ))}
            </select>
          </label>
          <CiPicker
            id="relationship-target"
            busy={add.isPending}
            exclude={[item.id]}
            onPick={(target) => add.mutate({ kind, targetId: target.id }, { onSuccess: () => setAdding(false) })}
          />
        </div>
      )}
      {error && (
        <p role="alert" className="text-sm text-destructive">
          {error}
        </p>
      )}
    </Card>
  );
}

function LinkedWorkItems({ id }: { id: string }) {
  const workItems = useItemWorkItems(id);
  return (
    <Card className="grid gap-3">
      <h2 className="font-semibold">Work items</h2>
      {workItems.isError ? (
        <p role="alert" className="text-sm text-destructive">
          {workItems.error.message}
        </p>
      ) : workItems.isPending ? (
        <p role="status" className="text-sm text-muted-foreground">Loading…</p>
      ) : workItems.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">No work items you can see are linked.</p>
      ) : (
        <ul className="grid gap-1">
          {workItems.data.map((w) => (
            <li key={w.id} className="text-sm">
              <Link to="/work-items/$id" params={{ id: w.id }} className="underline-offset-4 hover:underline">
                {w.number} {w.title}
              </Link>{" "}
              <span className="text-xs text-muted-foreground">({w.stateCategory})</span>
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}

export function CiPage({ id }: { id: string }) {
  const me = useMe();
  const types = useCiTypes();
  const item = useConfigurationItem(id);
  const update = useUpdateConfigurationItem();
  const unlink = useUnlinkConfigurationItem();
  const type = useType(item.data?.item.typeKey ?? "");
  // Edit against the version the form opened with, so a background refetch can't move the ETag under the user.
  const [editing, setEditing] = useState<{ item: ConfigurationItem; etag: string | undefined } | null>(null);
  const canManage = canManageCmdb(me.data);

  if (item.isPending) return <p role="status" className="text-muted-foreground">Loading…</p>;
  if (item.isError) {
    return (
      <p role="alert" className="text-destructive">
        {item.error instanceof ApiError && item.error.status === 404 ? "This configuration item doesn't exist." : item.error.message}
      </p>
    );
  }

  const { item: current, etag } = item.data;
  const typeName = types.find((t) => t.key === current.typeKey)?.name ?? current.typeKey;
  const ext = extensionDisplay(type.data?.fields ?? [], current.ext ?? null);
  // Who set a field is only worth saying when it isn't the same for all of them.
  const coreSetBy = [["name", "Name"], ["description", "Description"], ["status", "Status"], ["ownerGroupId", "Support group"]]
    .filter(([key]) => current.fieldSources[key])
    .map(([key, label]) => `${label} set by ${sourceLabel(current.fieldSources[key])}`)
    .join(", ");
  const mixedSources = new Set(Object.values(current.fieldSources)).size > 1;

  return (
    <section className="mx-auto grid max-w-4xl gap-4">
      <div className="flex items-start justify-between gap-4">
        <div>
          <p className="text-sm text-muted-foreground">
            {typeName} · {current.status}
            {current.ownerGroup ? ` · supported by ${current.ownerGroup.name}` : ""}
          </p>
          <h1 className="text-xl font-semibold">{current.name}</h1>
          {current.sources.map((source) => (
            <p key={source.source} className="text-sm text-muted-foreground">
              Synced by {source.source} as {source.externalId}
              {source.lastSeenAt ? `, last seen ${dateFormat.format(new Date(source.lastSeenAt))}` : ""}.
              {source.missingSince && ` It has been missing there since ${dateFormat.format(new Date(source.missingSince))}.`}
              {canManage && (
                <>
                  {" "}
                  <button
                    type="button"
                    aria-label={current.sources.length > 1 ? `Unlink ${source.source}` : undefined}
                    className="underline underline-offset-4 disabled:opacity-50"
                    disabled={unlink.isPending}
                    onClick={() => {
                      if (window.confirm(`Stop ${source.source} syncing this item? Its next sync of ${source.externalId} creates or links another item.`)) {
                        unlink.mutate({ id: current.id, source: source.source, etag });
                      }
                    }}
                  >
                    Unlink
                  </button>
                </>
              )}
            </p>
          ))}
          {current.sources.length > 0 && (
            <p className="text-sm text-muted-foreground">
              A sync can replace changes made here, unless the type&apos;s{" "}
              <Link to="/cmdb/precedence" className="underline underline-offset-4">
                source precedence
              </Link>{" "}
              puts people first.
              {mixedSources && ` ${coreSetBy}.`}
            </p>
          )}
          {unlink.error && (
            <p role="alert" className="text-sm text-destructive">
              {unlink.error.message}
            </p>
          )}
        </div>
        {canManage && !editing && (
          <Button variant="outline" onClick={() => setEditing({ item: current, etag })}>
            Edit
          </Button>
        )}
      </div>
      {canManage && !editing && <CiCommands itemId={current.id} typeKey={current.typeKey} etag={etag} />}
      {editing ? (
        <>
          {generalError(update.error) && (
            <p role="alert" className="text-sm text-destructive">
              {generalError(update.error)}
            </p>
          )}
          <Card>
            <CiForm
              initial={editing.item}
              types={types}
              submitting={update.isPending}
              serverErrors={fieldErrors(update.error)}
              onSubmit={(values) =>
                update.mutate(
                  {
                    id,
                    etag: editing.etag,
                    // A full replace: keep the owner group as it is.
                    request: { name: values.name, description: values.description, status: values.status, ownerGroupId: editing.item.ownerGroup?.id ?? null, ext: values.ext },
                  },
                  { onSuccess: () => setEditing(null) },
                )
              }
            />
          </Card>
        </>
      ) : (
        <Card className="grid gap-3">
          {current.description ? <p className="whitespace-pre-wrap text-sm">{current.description}</p> : <p className="text-sm text-muted-foreground">No description.</p>}
          {ext.length > 0 && (
            <dl className="grid grid-cols-2 gap-2 sm:grid-cols-3">
              {ext.map((value) => (
                <div key={value.key}>
                  <dt className="text-xs text-muted-foreground">{value.label}</dt>
                  <dd className="text-sm break-words">
                    <ExtensionValue value={value} />
                    {mixedSources && current.fieldSources[`ext.${value.key}`] && (
                      <span className="block text-xs text-muted-foreground">Set by {sourceLabel(current.fieldSources[`ext.${value.key}`])}</span>
                    )}
                  </dd>
                </div>
              ))}
            </dl>
          )}
        </Card>
      )}
      <Relationships item={current} canManage={canManage} />
      <LinkedWorkItems id={id} />
    </section>
  );
}
