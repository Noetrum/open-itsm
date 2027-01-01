import { ciStatusName } from "@/workItems/fieldCatalog";
import { stateName } from "./filters";
import { Link, useNavigate } from "@tanstack/react-router";
import { useMemo, useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import {
  useAddRelationship,
  useChooseListColumns,
  useConfigurationItem,
  useConfigurationItems,
  useCreateConfigurationItem,
  useItemAgreements,
  useItemWorkItems,
  useListColumns,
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
import { AgreementTable } from "@/cmdb/AgreementTable";
import { canReadContracts } from "@/cmdb/agreementModel";
import { CiBulkCommands } from "@/cmdb/CiBulkCommands";
import { CiFields } from "@/cmdb/CiFields";
import { CiCommands } from "@/cmdb/CiCommands";
import { CiForm } from "@/cmdb/CiForm";
import { ciStatuses, staleOptions, toAdvanced, type CiListSearch } from "@/cmdb/ciListSearch";
import { CiPicker } from "@/cmdb/CiPicker";
import { canReadLicences } from "@/cmdb/licenceModel";
import { CiTable } from "@/cmdb/CiTable";
import { ItemHistory } from "@/cmdb/ItemHistory";
import { InstalledSoftware } from "@/cmdb/InstalledSoftware";
import { canBulkUpdateCmdb, canManageCmdb, canReadCmdbHistory, relationshipKindName, relationshipKinds, relationshipPhrase, sourceLabel } from "@/cmdb/cmdbModel";
import { Button, buttonVariants } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { ColumnsMenu } from "@/listColumns/ColumnsMenu";
import { ciColumns, shownColumns } from "@/listColumns/listColumns";
import { useResetKey } from "@/lib/useResetKey";
import { QueryBuilder } from "@/search/QueryBuilder";
import { listError, nothingMatches } from "@/search/searchText";
import { SearchTips } from "@/search/SearchTips";
import { SearchBox } from "@/workItems/SearchBox";
import { PageTitle } from "@/components/ui/PageTitle";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { Select } from "@/components/ui/input";
import { confirmAction } from "@/components/ui/confirm";
import { Server } from "lucide-react";
import { locale, rich, shipped, t } from "@/i18n/i18n";

const linkButton = buttonVariants();
const dateFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium" });

function useCiTypes() {
  const types = useTypes();
  return useMemo(() => (types.data ?? []).filter((type) => type.family === "ConfigurationItem"), [types.data]);
}

function generalError(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : undefined;
  if (error.status === 412) return t("Someone else changed this item. Reload it to see their changes, then try again.|configuration item");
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
  const chosenColumns = useListColumns();
  const chooseColumns = useChooseListColumns();
  const columns = shownColumns(ciColumns, chosenColumns.data?.configurationItems, chosenColumns.data?.defaults.configurationItems);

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
  const canBulkUpdate = canBulkUpdateCmdb(me.data);
  const commands = useMyCiCommands({ enabled: canManage });
  const canRunCommands = canManage && (commands.data?.length ?? 0) > 0;
  // Ticks and an open command belong to the search they were made on: another one must not inherit them.
  const listKey = JSON.stringify(query);
  const [ticks, setTicks] = useState<{ on: string; ids: ReadonlySet<string> }>({ on: "", ids: new Set() });
  const tickedIds = ticks.on === listKey ? ticks.ids : new Set<string>();
  const ticked = rows.filter((row) => tickedIds.has(row.id)).map((row) => row.id);
  const [bulkOpen, setBulkOpen] = useState<{ on: string; what: "command" | "update" } | null>(null);
  const openBulk = bulkOpen?.on === listKey && (bulkOpen.what === "update" ? canBulkUpdate : canRunCommands) ? bulkOpen.what : null;
  const toggleBulk = (what: "command" | "update") => setBulkOpen(openBulk === what ? null : { on: listKey, what });
  const selectedCount = ticked.length > 0 && ` ${t("({count} selected)", { count: ticked.length })}`;

  return (
    <section className="grid gap-4">
      <div className="flex items-end justify-between gap-4">
        <PageTitle>{t("Configuration items")}</PageTitle>
        <div className="flex flex-wrap gap-2">
          <Link to="/cmdb/software" className={buttonVariants({ variant: "outline" })}>
            {t("Software")}
          </Link>
          {canReadLicences(me.data) && (
            <Link to="/cmdb/licences" className={buttonVariants({ variant: "outline" })}>
              {t("Licences")}
            </Link>
          )}
          {canReadContracts(me.data) && (
            <Link to="/cmdb/contracts" className={buttonVariants({ variant: "outline" })}>
              {t("Contracts")}
            </Link>
          )}
          {canManage && (
            <>
              {canBulkUpdate && (
                <Button variant="outline" aria-expanded={openBulk === "update"} onClick={() => toggleBulk("update")}>
                  {t("Bulk update")}{selectedCount}
                </Button>
              )}
              {canRunCommands && (
                <Button variant="outline" aria-expanded={openBulk === "command"} onClick={() => toggleBulk("command")}>
                  {t("Run a command")}{selectedCount}
                </Button>
              )}
              <Link to="/cmdb/import" className={buttonVariants({ variant: "outline" })}>
                {t("Import CSV")}
              </Link>
              <Link to="/cmdb/identification" className={buttonVariants({ variant: "outline" })}>
                {t("Identification rules")}
              </Link>
              <Link to="/cmdb/precedence" className={buttonVariants({ variant: "outline" })}>
                {t("Source precedence")}
              </Link>
              <Link to="/cmdb/new" className={linkButton}>
                {t("New item")}
              </Link>
            </>
          )}
        </div>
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
          placeholder={t("Words or manufacturer:apple")}
        />
        {!advanced && (
          <>
            <label className="grid gap-1.5 text-sm font-semibold text-label">
              {t("Type")}
              <Select value={type ?? ""} onChange={(e) => change({ type: e.target.value })}>
                <option value="">{t("Any")}</option>
                {types.map((type) => (
                  <option key={type.key} value={type.key}>
                    {shipped(type.name)}
                  </option>
                ))}
              </Select>
            </label>
            <label className="grid gap-1.5 text-sm font-semibold text-label">
              {t("Status")}
              <Select value={status ?? ""} onChange={(e) => change({ status: ciStatuses.find((s) => s === e.target.value) })}>
                <option value="">{t("Any")}</option>
                {ciStatuses.map((s) => (
                  <option key={s} value={s}>
                    {ciStatusName(s)}
                  </option>
                ))}
              </Select>
            </label>
            <label className="grid gap-1.5 text-sm font-semibold text-label">
              {t("Last synced")}
              <Select value={notSeen ?? ""} onChange={(e) => change({ notSeen: e.target.value === "" ? undefined : Number(e.target.value) })}>
                <option value="">{t("Any")}</option>
                {staleOptions.map((days) => (
                  <option key={days} value={days}>
                    {t("Not seen for {count} days", { count: days })}
                  </option>
                ))}
              </Select>
            </label>
          </>
        )}
        <label className="flex h-9 items-center gap-2 text-sm">
          <input type="checkbox" checked={expiring} onChange={(e) => change({ expiring: e.target.checked || undefined })} />
          {t("Expiring soon")}
        </label>
        <Button variant="outline" aria-expanded={advanced} disabled={!advanced && allTypes.data === undefined} onClick={toggleAdvanced}>
          {advanced ? t("Simple filters") : t("Advanced search")}
        </Button>
        <ColumnsMenu
          saved={chosenColumns}
          set={ciColumns}
          columns={columns}
          typeKeys={[...(type ? [type] : []), ...rows.map((row) => row.typeKey)]}
          onChange={(next) => chooseColumns.mutate({ list: "ConfigurationItems", columns: next })}
          error={chooseColumns.error?.message}
        />
      </div>
      <SearchTips family="ConfigurationItem" />
      {advanced && (
        <div className="grid gap-3 rounded-lg border p-4">
          <QueryBuilder key={builderKey} family="ConfigurationItem" initial={filter ?? "true"} onSearch={runFilter} />
          <p className="text-xs text-muted-foreground">{t("Going back to the simple filters clears these conditions.")}</p>
        </div>
      )}
      {openBulk && (
        <CiBulkCommands
          key={`${openBulk} ${listKey}`}
          canUndo={canBulkUpdate}
          updateType={openBulk === "update" ? (type ?? "configuration_item") : undefined}
          selected={ticked}
          query={query}
          onClearSelection={() => setTicks({ on: listKey, ids: new Set() })}
          onClose={() => setBulkOpen(null)}
        />
      )}
      {items.isError ? (
        <ErrorMessage onRetry={() => void items.refetch()}>{listError(items.error)}</ErrorMessage>
      ) : items.isPending ? (
        <Loading />
      ) : rows.length === 0 ? (
        <EmptyState icon={Server}>{q ? nothingMatches(q) : t("No configuration items found.")}</EmptyState>
      ) : (
        <>
          <CiTable items={rows} columns={columns} selection={canBulkUpdate || canRunCommands ? { ids: tickedIds, onChange: (ids) => setTicks({ on: listKey, ids }) } : undefined} />
          {items.hasNextPage && (
            <Button variant="outline" onClick={() => void items.fetchNextPage()} disabled={items.isFetchingNextPage}>
              {items.isFetchingNextPage ? t("Loading…") : t("Load more")}
            </Button>
          )}
        </>
      )}
    </section>
  );
}

export function NewCiPage() {
  const navigate = useNavigate();
  const types = useCiTypes().filter((type) => !type.isAbstract);
  const create = useCreateConfigurationItem();
  return (
    <section className="mx-auto grid max-w-3xl gap-4">
      <PageTitle>{t("New configuration item")}</PageTitle>
      {generalError(create.error) && (
        <p role="alert" className="text-sm text-destructive">
          {generalError(create.error)}
        </p>
      )}
      {types.length === 0 ? (
        <Loading />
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
        <CardTitle className="mr-auto">{t("Relationships")}</CardTitle>
        {relationships.data && relationships.data.length > 0 && (
          <Link to="/cmdb/$id/impact" params={{ id: item.id }} className={buttonVariants({ size: "sm", variant: "outline" })}>
            {t("Impact map")}
          </Link>
        )}
        {canManage && item.status !== "Retired" && !adding && (
          <Button size="sm" variant="outline" onClick={() => setAdding(true)}>
            {t("Add")}
          </Button>
        )}
      </div>
      {relationships.isError ? (
        <ErrorMessage onRetry={() => void relationships.refetch()}>{relationships.error.message}</ErrorMessage>
      ) : relationships.isPending ? (
        <Loading />
      ) : relationships.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t("No relationships.")}</p>
      ) : (
        <ul className="grid gap-1">
          {relationships.data.map((r) => (
            <li key={r.id} className="flex items-center justify-between gap-2 text-sm">
              <span className="text-muted-foreground">
                {relationshipPhrase(
                  r.kind,
                  r.direction,
                  <Link to="/cmdb/$id" params={{ id: r.other.id }} className="text-foreground underline-offset-4 hover:underline">
                    {r.other.name}
                  </Link>,
                )}
              </span>
              {canManage && (
                <Button size="sm" variant="ghost" disabled={remove.isPending} onClick={() => remove.mutate(r.id)}>
                  {t("Remove")}
                </Button>
              )}
            </li>
          ))}
        </ul>
      )}
      {adding && (
        <div className="grid gap-2">
          <label className="grid gap-1.5 text-sm font-semibold text-label">
            {t("This item…")}
            <Select className="w-fit" value={kind} onChange={(e) => setKind(e.target.value as RelationshipKind)}>
              {relationshipKinds.map((k) => (
                <option key={k} value={k}>
                  {relationshipKindName(k)}
                </option>
              ))}
            </Select>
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
      <CardTitle>{t("Work items")}</CardTitle>
      {workItems.isError ? (
        <ErrorMessage onRetry={() => void workItems.refetch()}>{workItems.error.message}</ErrorMessage>
      ) : workItems.isPending ? (
        <Loading />
      ) : workItems.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t("No work items you can see are linked.")}</p>
      ) : (
        <ul className="grid gap-1">
          {workItems.data.map((w) => (
            <li key={w.id} className="text-sm">
              <Link to="/work-items/$id" params={{ id: w.id }} className="underline-offset-4 hover:underline">
                {w.number} {w.title}
              </Link>{" "}
              <span className="text-xs text-muted-foreground">({stateName(w.stateCategory)})</span>
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}

/** Shown only when there are any, to people who may see them. */
function ItemAgreements({ id }: { id: string }) {
  const enabled = canReadContracts(useMe().data);
  const agreements = useItemAgreements(id, { enabled });
  if (!enabled || agreements.isPending || (agreements.isSuccess && agreements.data.length === 0)) return null;
  return (
    <Card className="grid gap-3">
      <CardTitle>{t("Contracts and orders")}</CardTitle>
      {agreements.isError ? <ErrorMessage onRetry={() => void agreements.refetch()}>{agreements.error.message}</ErrorMessage> : <AgreementTable agreements={agreements.data} />}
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

  if (item.isPending) return <Loading />;
  if (item.isError) {
    return (
      <p role="alert" className="text-destructive">
        {item.error instanceof ApiError && item.error.status === 404 ? t("This configuration item doesn't exist.") : item.error.message}
      </p>
    );
  }

  const { item: current, etag } = item.data;
  const typeName = shipped(types.find((type) => type.key === current.typeKey)?.name ?? current.typeKey);
  // Who set a field is only worth saying when it isn't the same for all of them.
  const coreSetBy = [["name", t("Name")], ["description", t("Description")], ["status", t("Status")], ["ownerGroupId", t("Support group")]]
    .filter(([key]) => current.fieldSources[key])
    .map(([key, label]) => t("{field} set by {source}", { field: label, source: sourceLabel(current.fieldSources[key]) }))
    .join(", ");
  const mixedSources = new Set(Object.values(current.fieldSources)).size > 1;

  return (
    <section className="mx-auto grid max-w-4xl gap-4">
      <div className="flex items-start justify-between gap-4">
        <div>
          <p className="text-sm text-muted-foreground">
            {typeName} · {ciStatusName(current.status)}
            {current.ownerGroup ? ` · ${t("supported by {name}", { name: current.ownerGroup.name })}` : ""}
          </p>
          <PageTitle>{current.name}</PageTitle>
          {current.sources.map((source) => (
            <p key={source.source} className="text-sm text-muted-foreground">
              {source.lastSeenAt
                ? t("Synced by {source} as {id}, last seen {when}.", { source: source.source, id: source.externalId, when: dateFormat.format(new Date(source.lastSeenAt)) })
                : t("Synced by {source} as {id}.", { source: source.source, id: source.externalId })}
              {source.missingSince && ` ${t("It has been missing there since {when}.", { when: dateFormat.format(new Date(source.missingSince)) })}`}
              {canManage && (
                <>
                  {" "}
                  <button
                    type="button"
                    aria-label={current.sources.length > 1 ? t("Unlink {name}", { name: source.source }) : undefined}
                    className="underline underline-offset-4 disabled:opacity-50"
                    disabled={unlink.isPending}
                    onClick={async () => {
                      if (await confirmAction({ title: t("Stop {source} syncing this item?", { source: source.source }), description: t("Its next sync of {id} creates or links another item.", { id: source.externalId }), action: t("Unlink") })) {
                        unlink.mutate({ id: current.id, source: source.source, etag });
                      }
                    }}
                  >
                    {t("Unlink")}
                  </button>
                </>
              )}
            </p>
          ))}
          {current.sources.length > 0 && (
            <p className="text-sm text-muted-foreground">
              {rich("A sync can replace changes made here, unless the type's {link} puts people first.", {
                link: (
                  <Link to="/cmdb/precedence" className="underline underline-offset-4">
                    {t("source precedence")}
                  </Link>
                ),
              })}
              {mixedSources && ` ${coreSetBy}.`}
            </p>
          )}
          {unlink.error && (
            <ErrorMessage>{unlink.error.message}</ErrorMessage>
          )}
        </div>
        {canManage && !editing && (
          <Button variant="outline" onClick={() => setEditing({ item: current, etag })}>
            {t("Edit")}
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
          <CiFields item={current} type={type.data} showSources={mixedSources} />
          {type.isError && <ErrorMessage onRetry={() => void type.refetch()}>{t("This type's other fields couldn't be loaded: {problem}", { problem: type.error.message })}</ErrorMessage>}
        </Card>
      )}
      <Relationships item={current} canManage={canManage} />
      <ItemAgreements id={id} />
      <InstalledSoftware id={id} />
      <LinkedWorkItems id={id} />
      {canReadCmdbHistory(me.data) && <ItemHistory id={id} fields={type.data?.fields ?? []} />}
    </section>
  );
}
