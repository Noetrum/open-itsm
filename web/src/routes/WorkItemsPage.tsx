import { Download, PencilLine, SearchX, SlidersHorizontal, Terminal, X } from "lucide-react";
import { useEffect, useMemo, useState } from "react";
import { exportWorkItems, useChooseListColumns, useDeleteView, useListColumns, useMe, useMyPerson, useMyWorkItemCommands, useSavedViews, useSaveView, useWorkItems, type SavedView } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Label } from "@/components/ui/label";
import { Input, Select } from "@/components/ui/input";
import { QueryBuilder } from "@/search/QueryBuilder";
import { listError, nothingMatches } from "@/search/searchText";
import { SearchTips } from "@/search/SearchTips";
import { toLocalInput } from "@/forms/localDateTime";
import { useResetKey } from "@/lib/useResetKey";
import { ColumnsMenu } from "@/listColumns/ColumnsMenu";
import { shownColumns, workItemColumns } from "@/listColumns/listColumns";
import { BulkCommands } from "@/workItems/BulkCommands";
import { GroupedWorkItems } from "@/workItems/GroupedWorkItems";
import { groupOptions, nextSort, readListSearch, rememberListSearch, type GroupField, type ListSearch } from "@/workItems/listSearch";
import { NewWorkItemMenu } from "@/workItems/NewWorkItemMenu";
import { SearchBox } from "@/workItems/SearchBox";
import { buildFilter, coreTypeOptions, emptyCriteria, filterToSave, parseFilter, priorities, updatedOptions, viewNameMaxLength, type ViewCriteria } from "@/workItems/viewFilter";
import { stateCategories, stateName } from "./filters";
import { WorkItemsTable } from "./WorkItemsTable";
import { confirmAction } from "@/components/ui/confirm";
import { DisclosureMenu, menuLink } from "@/components/DisclosureMenu";
import { PageHeader } from "@/components/ui/PageHeader";
import { cn } from "@/lib/utils";
import { saveBlob } from "@/lib/saveBlob";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { midSentence, t } from "@/i18n/i18n";

/** What a saved view of everything holds; the address leaves it out. */
const everything = filterToSave(emptyCriteria, undefined);

/** Downloads the list as filtered and searched now, as CSV. */
function ExportButton({ filter, search, sort }: { filter: string | undefined; search: string | undefined; sort: string | undefined }) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  return (
    <div className="grid gap-1">
      <Button
        variant="outline"
        disabled={busy}
        onClick={() => {
          setBusy(true);
          setError(null);
          exportWorkItems(filter, search, sort)
            .then((blob) => {
              saveBlob(blob, `work-items-${toLocalInput(new Date().toISOString()).slice(0, 10)}.csv`);
            })
            .catch((e: unknown) => setError(e instanceof Error ? e.message : t("The export failed.")))
            .finally(() => setBusy(false));
        }}
      >
        <Download aria-hidden="true" />
        {busy ? t("Exporting…") : t("Export CSV")}
      </Button>
      {error && (
        <p role="alert" className="max-w-xs text-xs text-destructive">
          {error}
        </p>
      )}
    </div>
  );
}

interface WorkItemsPageProps {
  /** The list as the page's address describes it. */
  search: ListSearch;
  onSearchChange: (search: ListSearch) => void;
}

export function WorkItemsPage({ search: address, onSearchChange }: WorkItemsPageProps) {
  const me = useMyPerson();
  const meId = me.data?.id;
  const views = useSavedViews();
  const saveView = useSaveView();
  const chosenColumns = useListColumns();
  const chooseColumns = useChooseListColumns();
  const deleteView = useDeleteView();

  const { filter, q: search = "", view: viewId = "", sort, group } = address;
  // Null when only advanced search can show the filter, which may be from a saved view or a shared link.
  const parsed = filter === undefined ? emptyCriteria : parseFilter(filter, meId);
  const criteria = parsed ?? emptyCriteria;
  const [builderKey, expectFilter] = useResetKey(filter ?? "");
  // Open only for the filter it was opened on: another one, from a link say, starts with the simple controls again.
  const [builderOpenAt, setBuilderOpenAt] = useState<number | null>(null);
  // "Assigned to me" is only recognised once we know who that is.
  const advanced = builderOpenAt === builderKey || (parsed === null && !me.isPending);
  const [searchKey, expectSearch] = useResetKey(search);
  const [naming, setNaming] = useState(false);
  // Only on small screens, where they would push the list out of sight.
  const [filtersOpen, setFiltersOpen] = useState(false);
  const [name, setName] = useState("");

  useEffect(() => rememberListSearch(address), [address]);

  const query = useWorkItems(filter, search || undefined, { sort, keepPrevious: true, enabled: group === undefined });
  const items = query.data?.pages.flatMap((page) => page.items) ?? [];
  const account = useMe();
  const canUpdate = account.data?.permissions.some((p) => p.permission === "workitems.update") ?? false;
  const canBulkUpdate = canUpdate && (account.data?.permissions.some((p) => p.permission === "workitems.bulk_update") ?? false);
  const commands = useMyWorkItemCommands({ enabled: canUpdate });
  const canRunCommands = canUpdate && (commands.data?.length ?? 0) > 0;
  // Ticks and an open command belong to the search they were made on: another one must not inherit them.
  const listKey = JSON.stringify([filter, search, group]);
  const [ticks, setTicks] = useState<{ on: string; ids: ReadonlySet<string> }>({ on: "", ids: new Set() });
  const tickedIds = ticks.on === listKey ? ticks.ids : new Set<string>();
  // Groups load their own items, so there the ticks themselves are all there is to go by.
  const ticked = group ? [...tickedIds] : items.filter((item) => tickedIds.has(item.id)).map((item) => item.id);
  const selection = canBulkUpdate || canRunCommands ? { ids: tickedIds, onChange: (ids: ReadonlySet<string>) => setTicks({ on: listKey, ids }) } : undefined;
  const [bulkOpen, setBulkOpen] = useState<{ on: string; what: "command" | "update" } | null>(null);
  const openBulk = bulkOpen?.on === listKey && (bulkOpen.what === "update" ? canBulkUpdate : canRunCommands) ? bulkOpen.what : null;
  const toggleBulk = (what: "command" | "update") => setBulkOpen(openBulk === what ? null : { on: listKey, what });
  const selectedCount = ticked.length > 0 && ` ${t("({count} selected)", { count: ticked.length })}`;
  const selected = views.data?.find((v) => v.id === viewId);
  const ownColumns = chosenColumns.data?.workItems;
  const defaultColumns = chosenColumns.data?.defaults.workItems;
  const columns = useMemo(() => shownColumns(workItemColumns, address.columns?.split(","), ownColumns, defaultColumns), [address.columns, ownColumns, defaultColumns]);
  const columnTypes = [...(criteria.coreType ? [criteria.coreType] : []), ...items.map((item) => item.typeKey)];
  const savedFilter = filter ?? everything;
  const changed = selected !== undefined && (savedFilter !== selected.filter || (search || null) !== (selected.search ?? null) || (sort ?? null) !== (selected.sort ?? null) || (group ?? null) !== (selected.groupBy ?? null) || (address.columns ?? null) !== (selected.columns?.join(",") ?? null));
  /** The list as it is now, for saving. */
  const layout = { filter: savedFilter, search: search || null, sort: sort ?? null, groupBy: group ?? null, columns: address.columns?.split(",") ?? null };
  const mutationError = saveView.error ?? deleteView.error;

  function change(patch: Partial<ListSearch>) {
    const next = { ...address, ...patch };
    // Absent rather than empty, so the address stays short.
    onSearchChange(Object.fromEntries(Object.entries(next).filter(([, value]) => value !== undefined && value !== "")));
  }

  /** A view's columns change with the view, and are kept by updating it; without one they're the person's own. */
  function changeColumns(next: readonly string[] | null) {
    if (selected || address.columns) change({ columns: next?.join(",") });
    else chooseColumns.mutate({ list: "WorkItems", columns: next });
  }

  function update(patch: Partial<ViewCriteria>) {
    change({ filter: buildFilter({ ...criteria, ...patch }, meId) });
  }

  function runSearch(text: string) {
    expectSearch(text);
    change({ q: text });
  }

  function runFilter(text: string) {
    const wanted = text === everything ? undefined : text;
    expectFilter(wanted ?? "");
    setBuilderOpenAt(builderKey);
    change({ filter: wanted });
  }

  function apply(view: SavedView | undefined) {
    saveView.reset();
    deleteView.reset();
    setBuilderOpenAt(null);
    const wanted = view?.filter === everything ? undefined : view?.filter;
    // Read like an address, so a value this version doesn't know is left out.
    const { sort, group, columns } = readListSearch({ sort: view?.sort, group: view?.groupBy, columns: view?.columns?.join(",") });
    change({ view: view?.id, filter: wanted, q: view?.search ?? undefined, sort, group, columns });
  }

  function showSimple() {
    setBuilderOpenAt(null);
    if (parsed === null) change({ filter: undefined });
  }

  function saveAs() {
    saveView.mutate(
      { body: { name: name.trim(), ...layout } },
      {
        onSuccess: (view) => {
          change({ view: view.id });
          setNaming(false);
          setName("");
        },
      },
    );
  }

  async function removeView(view: SavedView) {
    if (await confirmAction({ title: t('Delete the view "{name}"?', { name: view.name }), description: t("The work items in it aren't affected."), action: t("Delete view") })) {
      deleteView.mutate(view.id, { onSuccess: () => apply(undefined) });
    }
  }

  function clearFilters() {
    setBuilderOpenAt(null);
    change({ filter: undefined, q: undefined, view: undefined, columns: undefined });
  }

  const chips = [
    search !== "" && { label: t("Search: {text}", { text: search }), remove: () => change({ q: undefined }) },
    criteria.stateCategory !== "" && { label: t("State: {name}", { name: stateName(criteria.stateCategory) }), remove: () => update({ stateCategory: "" }) },
    criteria.coreType !== "" && { label: t("Type: {name}", { name: coreTypeOptions.find((o) => o.key === criteria.coreType)?.label ?? criteria.coreType }), remove: () => update({ coreType: "" }) },
    criteria.priority !== "" && { label: t("Priority: {name}", { name: `P${criteria.priority}` }), remove: () => update({ priority: "" }) },
    criteria.assignee !== "" && { label: criteria.assignee === "me" ? t("Assigned to me") : t("Unassigned"), remove: () => update({ assignee: "" }) },
    criteria.updated !== "" && { label: t("Updated: {when}", { when: midSentence(updatedOptions.find((o) => o.key === criteria.updated)?.label ?? "") }), remove: () => update({ updated: "" }) },
  ].filter((c) => c !== false);
  const narrowed = search !== "" || filter !== undefined;

  return (
    <section className="grid gap-4">
      <PageHeader
        title={t("Work items")}
        actions={
          <>
            {canBulkUpdate && (
              <Button variant="outline" aria-expanded={openBulk === "update"} onClick={() => toggleBulk("update")}>
                <PencilLine aria-hidden="true" />
                {t("Bulk update")}
                {selectedCount}
              </Button>
            )}
            {canRunCommands && (
              <Button variant="outline" aria-expanded={openBulk === "command"} onClick={() => toggleBulk("command")}>
                <Terminal aria-hidden="true" />
                {t("Run a command")}
                {selectedCount}
              </Button>
            )}
            <ExportButton filter={filter} search={search || undefined} sort={sort} />
            <NewWorkItemMenu />
          </>
        }
      />

      <div className="flex flex-wrap items-end gap-3 rounded-lg border bg-background p-3 shadow-sm">
        <SearchBox key={searchKey} initial={search} onSearch={runSearch} placeholder={t("Words, INC000123 or type:incident")} />
        <div className="grid gap-1.5">
          <Label htmlFor="view">{t("View")}</Label>
          <Select id="view" value={viewId} onChange={(e) => apply(views.data?.find((v) => v.id === e.target.value))}>
            <option value="">{t("All work items")}</option>
            {views.data?.map((v) => (
              <option key={v.id} value={v.id}>
                {v.name}
              </option>
            ))}
          </Select>
        </div>
        {!advanced && (
          <Button variant="outline" className="sm:hidden" aria-expanded={filtersOpen} onClick={() => setFiltersOpen(!filtersOpen)}>
            <SlidersHorizontal aria-hidden="true" />
            {t("Filters")}
          </Button>
        )}
        {!advanced && (
          <div className={cn("contents", !filtersOpen && "max-sm:hidden")}>
            <div className="grid gap-1.5">
              <Label htmlFor="state">{t("State")}</Label>
              <Select id="state" value={criteria.stateCategory} onChange={(e) => update({ stateCategory: e.target.value })}>
                <option value="">{t("All|filter")}</option>
                {stateCategories.map((c) => (
                  <option key={c} value={c}>
                    {stateName(c)}
                  </option>
                ))}
              </Select>
            </div>
            <div className="grid gap-1.5">
              <Label htmlFor="coreType">{t("Type")}</Label>
              <Select id="coreType" value={criteria.coreType} onChange={(e) => update({ coreType: e.target.value })}>
                <option value="">{t("All|filter")}</option>
                {coreTypeOptions.map((o) => (
                  <option key={o.key} value={o.key}>
                    {o.label}
                  </option>
                ))}
              </Select>
            </div>
            <div className="grid gap-1.5">
              <Label htmlFor="priority">{t("Priority")}</Label>
              <Select id="priority" value={criteria.priority} onChange={(e) => update({ priority: e.target.value })}>
                <option value="">{t("All|filter")}</option>
                {priorities.map((p) => (
                  <option key={p} value={p}>
                    P{p}
                  </option>
                ))}
              </Select>
            </div>
            <div className="grid gap-1.5">
              <Label htmlFor="assignee">{t("Assigned to")}</Label>
              <Select id="assignee" value={criteria.assignee} onChange={(e) => update({ assignee: e.target.value as ViewCriteria["assignee"] })}>
                <option value="">{t("Anyone")}</option>
                <option value="me" disabled={!meId}>
                  {t("Me")}
                </option>
                <option value="unassigned">{t("Nobody")}</option>
              </Select>
            </div>

            <div className="grid gap-1.5">
              <Label htmlFor="updated">{t("Updated")}</Label>
              <Select id="updated" value={criteria.updated} onChange={(e) => update({ updated: e.target.value })}>
                <option value="">{t("Any time")}</option>
                {updatedOptions.map((o) => (
                  <option key={o.key} value={o.key}>
                    {o.label}
                  </option>
                ))}
              </Select>
            </div>
          </div>
        )}

        <div className="grid gap-1.5">
          <Label htmlFor="group">{t("Group by")}</Label>
          <Select id="group" value={group ?? ""} onChange={(e) => change({ group: (e.target.value || undefined) as GroupField | undefined })}>
            <option value="">{t("Nothing")}</option>
            {groupOptions.map((o) => (
              <option key={o.key} value={o.key}>
                {o.label}
              </option>
            ))}
          </Select>
        </div>

        <div className="flex flex-wrap items-end gap-2">
          <ColumnsMenu
            saved={chosenColumns}
            set={workItemColumns}
            columns={columns}
            // A grouped list loads its items group by group, so there the usual types stand in for them.
            typeKeys={columnTypes.length > 0 ? columnTypes : coreTypeOptions.map((o) => o.key)}
            onChange={changeColumns}
            note={selected ? t("These are the columns of “{name}”. Update the view to keep changes.", { name: selected.name }) : address.columns ? t("These columns came with the link. Reset them to see your own.") : undefined}
            error={chooseColumns.error?.message}
          />
          <Button variant="outline" aria-expanded={advanced} onClick={advanced ? showSimple : () => setBuilderOpenAt(builderKey)}>
            {advanced ? t("Simple filters") : t("Advanced search")}
          </Button>
          {naming ? (
            <form
              className="flex items-end gap-2"
              onSubmit={(e) => {
                e.preventDefault();
                saveAs();
              }}
            >
              <div className="grid gap-1.5">
                <Label htmlFor="viewName">{t("View name")}</Label>
                <Input id="viewName" value={name} maxLength={viewNameMaxLength} required autoFocus onChange={(e) => setName(e.target.value)} />
              </div>
              <Button type="submit" disabled={saveView.isPending || name.trim() === ""}>
                {t("Save")}
              </Button>
              <Button type="button" variant="ghost" onClick={() => setNaming(false)}>
                {t("Cancel")}
              </Button>
            </form>
          ) : (
            <DisclosureMenu label={t("View options")} variant="outline">
              <button type="button" data-menu-item className={menuLink} onClick={() => setNaming(true)}>
                {t("Save as view")}
              </button>
              {selected && (
                <button type="button" data-menu-item className={cn(menuLink, "text-destructive")} disabled={deleteView.isPending} onClick={() => void removeView(selected)}>
                  {t("Delete view")}
                </button>
              )}
            </DisclosureMenu>
          )}
          {selected && changed && !naming && (
            <Button variant="outline" disabled={saveView.isPending} onClick={() => saveView.mutate({ id: selected.id, body: { name: selected.name, ...layout } })}>
              {t('Update "{name}"', { name: selected.name })}
            </Button>
          )}
        </div>
      </div>

      <SearchTips family="WorkItem" />

      {!advanced && chips.length > 0 && (
        <div role="group" aria-label={t("Active filters")} className="flex flex-wrap items-center gap-2">
          {chips.map((chip) => (
            <button
              key={chip.label}
              type="button"
              aria-label={t("Remove filter {name}", { name: chip.label })}
              className="inline-flex cursor-pointer items-center gap-1.5 rounded-full bg-accent py-1 pr-2 pl-3 text-xs font-medium text-accent-foreground hover:bg-accent-foreground/15"
              onClick={chip.remove}
            >
              {chip.label}
              <X aria-hidden="true" className="size-3" />
            </button>
          ))}
          <Button variant="ghost" size="sm" onClick={clearFilters}>
            {t("Clear all")}
          </Button>
        </div>
      )}

      {advanced && (
        <div className="grid gap-3 rounded-lg border p-4">
          <QueryBuilder key={builderKey} initial={savedFilter} onSearch={runFilter} />
          <p className="text-xs text-muted-foreground">
            {t("Saving a view or exporting uses the search you last ran.")}
            {parsed === null && ` ${t("Going back to the simple filters clears it, because they can't show it.")}`}
          </p>
        </div>
      )}
      {mutationError && (
        <p role="alert" className="text-destructive">
          {mutationError.message}
        </p>
      )}

      {openBulk && (
        <BulkCommands
          key={`${openBulk} ${listKey}`}
          canUndo={canBulkUpdate}
          updateType={openBulk === "update" ? criteria.coreType || "work_item" : undefined}
          selected={ticked}
          filter={filter}
          search={search || undefined}
          onClearSelection={() => setTicks({ on: listKey, ids: new Set() })}
          onClose={() => setBulkOpen(null)}
        />
      )}

      {group ? (
        <GroupedWorkItems by={group} columns={columns} filter={filter} search={search || undefined} sort={sort} onSort={(field) => change({ sort: nextSort(sort, field) })} selection={selection} />
      ) : query.isPending ? (
        <Loading rows={8} />
      ) : query.isError ? (
        <ErrorMessage onRetry={() => void query.refetch()}>{listError(query.error)}</ErrorMessage>
      ) : (
        <div aria-busy={query.isPlaceholderData} className={query.isPlaceholderData ? "grid gap-4 opacity-60" : "grid gap-4"}>
          {items.length === 0 ? (
            <EmptyState
              icon={SearchX}
              action={
                narrowed && (
                  <Button variant="outline" onClick={clearFilters}>
                    {t("Clear filters")}
                  </Button>
                )
              }
            >
              {search ? nothingMatches(search) : narrowed ? t("No work items match these filters.") : t("No work items yet.")}
            </EmptyState>
          ) : (
            <WorkItemsTable
              items={items}
              columns={columns}
              sort={sort}
              onSort={(field) => change({ sort: nextSort(sort, field) })}
              selection={selection}
            />
          )}
          {query.hasNextPage && (
            <Button variant="outline" onClick={() => void query.fetchNextPage()} disabled={query.isFetchingNextPage}>
              {query.isFetchingNextPage ? t("Loading…") : t("Load more")}
            </Button>
          )}
        </div>
      )}
    </section>
  );
}
