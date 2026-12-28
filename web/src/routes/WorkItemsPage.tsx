import { useEffect, useState } from "react";
import { exportWorkItems, useDeleteView, useMe, useMyPerson, useMyWorkItemCommands, useSavedViews, useSaveView, useWorkItems, type SavedView } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Label } from "@/components/ui/label";
import { Input, Select } from "@/components/ui/input";
import { QueryBuilder } from "@/search/QueryBuilder";
import { useResetKey } from "@/lib/useResetKey";
import { BulkCommands } from "@/workItems/BulkCommands";
import { GroupedWorkItems } from "@/workItems/GroupedWorkItems";
import { groupOptions, nextSort, readListSearch, rememberListSearch, type GroupField, type ListSearch } from "@/workItems/listSearch";
import { NewWorkItemMenu } from "@/workItems/NewWorkItemMenu";
import { SearchBox } from "@/workItems/SearchBox";
import { buildFilter, coreTypeOptions, emptyCriteria, filterToSave, parseFilter, priorities, updatedOptions, viewNameMaxLength, type ViewCriteria } from "@/workItems/viewFilter";
import { stateCategories } from "./filters";
import { WorkItemsTable } from "./WorkItemsTable";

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
              const url = URL.createObjectURL(blob);
              const link = document.createElement("a");
              link.href = url;
              link.download = `work-items-${new Date().toISOString().slice(0, 10)}.csv`;
              link.click();
              setTimeout(() => URL.revokeObjectURL(url), 60_000);
            })
            .catch((e: unknown) => setError(e instanceof Error ? e.message : "The export failed."))
            .finally(() => setBusy(false));
        }}
      >
        {busy ? "Exporting…" : "Export CSV"}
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
  const [name, setName] = useState("");

  useEffect(() => rememberListSearch(address), [address]);

  const query = useWorkItems(filter, search || undefined, { sort, keepPrevious: true, enabled: group === undefined });
  const items = query.data?.pages.flatMap((page) => page.items) ?? [];
  const account = useMe();
  const canUpdate = account.data?.permissions.some((p) => p.permission === "workitems.update") ?? false;
  const commands = useMyWorkItemCommands({ enabled: canUpdate });
  const canRunCommands = canUpdate && (commands.data?.length ?? 0) > 0;
  // Ticks and an open command belong to the search they were made on: another one must not inherit them.
  const listKey = JSON.stringify([filter, search, group]);
  const [ticks, setTicks] = useState<{ on: string; ids: ReadonlySet<string> }>({ on: "", ids: new Set() });
  const tickedIds = ticks.on === listKey ? ticks.ids : new Set<string>();
  // Groups load their own items, so there the ticks themselves are all there is to go by.
  const ticked = group ? [...tickedIds] : items.filter((item) => tickedIds.has(item.id)).map((item) => item.id);
  const selection = canRunCommands ? { ids: tickedIds, onChange: (ids: ReadonlySet<string>) => setTicks({ on: listKey, ids }) } : undefined;
  const [commandOpenOn, setCommandOpenOn] = useState<string | null>(null);
  const commandOpen = canRunCommands && commandOpenOn === listKey;
  const selected = views.data?.find((v) => v.id === viewId);
  const savedFilter = filter ?? everything;
  const changed = selected !== undefined && (savedFilter !== selected.filter || (search || null) !== (selected.search ?? null) || (sort ?? null) !== (selected.sort ?? null) || (group ?? null) !== (selected.groupBy ?? null));
  /** The list as it is now, for saving. */
  const layout = { filter: savedFilter, search: search || null, sort: sort ?? null, groupBy: group ?? null };
  const mutationError = saveView.error ?? deleteView.error;

  function change(patch: Partial<ListSearch>) {
    const next = { ...address, ...patch };
    // Absent rather than empty, so the address stays short.
    onSearchChange(Object.fromEntries(Object.entries(next).filter(([, value]) => value !== undefined && value !== "")));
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
    const { sort, group } = readListSearch({ sort: view?.sort, group: view?.groupBy });
    change({ view: view?.id, filter: wanted, q: view?.search ?? undefined, sort, group });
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

  return (
    <section className="grid gap-4">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <h1 className="text-xl font-semibold">Work items</h1>
        <div className="flex flex-wrap items-end gap-3">
          <SearchBox key={searchKey} initial={search} onSearch={runSearch} />
          {canRunCommands && (
            <Button variant="outline" aria-expanded={commandOpen} onClick={() => setCommandOpenOn(commandOpen ? null : listKey)}>
              Run a command{ticked.length > 0 && ` (${ticked.length} ticked)`}
            </Button>
          )}
          <ExportButton filter={filter} search={search || undefined} sort={sort} />
          <NewWorkItemMenu />
        </div>
      </div>

      <div className="flex flex-wrap items-end gap-3 rounded-lg border bg-muted/40 p-3">
        <div className="grid gap-1.5">
          <Label htmlFor="view">View</Label>
          <Select id="view" value={viewId} onChange={(e) => apply(views.data?.find((v) => v.id === e.target.value))}>
            <option value="">All work items</option>
            {views.data?.map((v) => (
              <option key={v.id} value={v.id}>
                {v.name}
              </option>
            ))}
          </Select>
        </div>
        {!advanced && (
          <>
            <div className="grid gap-1.5">
              <Label htmlFor="state">State</Label>
              <Select id="state" value={criteria.stateCategory} onChange={(e) => update({ stateCategory: e.target.value })}>
                <option value="">All</option>
                {stateCategories.map((c) => (
                  <option key={c} value={c}>
                    {c}
                  </option>
                ))}
              </Select>
            </div>
            <div className="grid gap-1.5">
              <Label htmlFor="coreType">Type</Label>
              <Select id="coreType" value={criteria.coreType} onChange={(e) => update({ coreType: e.target.value })}>
                <option value="">All</option>
                {coreTypeOptions.map((o) => (
                  <option key={o.key} value={o.key}>
                    {o.label}
                  </option>
                ))}
              </Select>
            </div>
            <div className="grid gap-1.5">
              <Label htmlFor="priority">Priority</Label>
              <Select id="priority" value={criteria.priority} onChange={(e) => update({ priority: e.target.value })}>
                <option value="">All</option>
                {priorities.map((p) => (
                  <option key={p} value={p}>
                    P{p}
                  </option>
                ))}
              </Select>
            </div>
            <div className="grid gap-1.5">
              <Label htmlFor="assignee">Assigned to</Label>
              <Select id="assignee" value={criteria.assignee} onChange={(e) => update({ assignee: e.target.value as ViewCriteria["assignee"] })}>
                <option value="">Anyone</option>
                <option value="me" disabled={!meId}>
                  Me
                </option>
                <option value="unassigned">Nobody</option>
              </Select>
            </div>

            <div className="grid gap-1.5">
              <Label htmlFor="updated">Updated</Label>
              <Select id="updated" value={criteria.updated} onChange={(e) => update({ updated: e.target.value })}>
                <option value="">Any time</option>
                {updatedOptions.map((o) => (
                  <option key={o.key} value={o.key}>
                    {o.label}
                  </option>
                ))}
              </Select>
            </div>
          </>
        )}

        <div className="grid gap-1.5">
          <Label htmlFor="group">Group by</Label>
          <Select id="group" value={group ?? ""} onChange={(e) => change({ group: (e.target.value || undefined) as GroupField | undefined })}>
            <option value="">Nothing</option>
            {groupOptions.map((o) => (
              <option key={o.key} value={o.key}>
                {o.label}
              </option>
            ))}
          </Select>
        </div>

        <div className="flex flex-wrap items-end gap-2">
          <Button variant="outline" aria-expanded={advanced} onClick={advanced ? showSimple : () => setBuilderOpenAt(builderKey)}>
            {advanced ? "Simple filters" : "Advanced search"}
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
                <Label htmlFor="viewName">View name</Label>
                <Input id="viewName" value={name} maxLength={viewNameMaxLength} required autoFocus onChange={(e) => setName(e.target.value)} />
              </div>
              <Button type="submit" disabled={saveView.isPending || name.trim() === ""}>
                Save
              </Button>
              <Button type="button" variant="ghost" onClick={() => setNaming(false)}>
                Cancel
              </Button>
            </form>
          ) : (
            <Button variant="outline" onClick={() => setNaming(true)}>
              Save as view
            </Button>
          )}
          {selected && changed && !naming && (
            <Button variant="outline" disabled={saveView.isPending} onClick={() => saveView.mutate({ id: selected.id, body: { name: selected.name, ...layout } })}>
              Update "{selected.name}"
            </Button>
          )}
          {selected && !naming && (
            <Button variant="ghost" disabled={deleteView.isPending} onClick={() => deleteView.mutate(selected.id, { onSuccess: () => apply(undefined) })}>
              Delete view
            </Button>
          )}
        </div>
      </div>

      {advanced && (
        <div className="grid gap-3 rounded-lg border p-4">
          <QueryBuilder key={builderKey} initial={savedFilter} onSearch={runFilter} />
          <p className="text-xs text-muted-foreground">
            Saving a view or exporting uses the search you last ran.
            {parsed === null && " Going back to the simple filters clears it, because they can't show it."}
          </p>
        </div>
      )}
      {mutationError && (
        <p role="alert" className="text-destructive">
          {mutationError.message}
        </p>
      )}

      {commandOpen && (
        <BulkCommands
          key={listKey}
          selected={ticked}
          filter={filter}
          search={search || undefined}
          onClearSelection={() => setTicks({ on: listKey, ids: new Set() })}
          onClose={() => setCommandOpenOn(null)}
        />
      )}

      {group ? (
        <GroupedWorkItems by={group} filter={filter} search={search || undefined} sort={sort} onSort={(field) => change({ sort: nextSort(sort, field) })} selection={selection} />
      ) : query.isPending ? (
        <p role="status" className="text-muted-foreground">Loading…</p>
      ) : query.isError ? (
        <p role="alert" className="text-destructive">
          {query.error.message}
        </p>
      ) : (
        <div aria-busy={query.isPlaceholderData} className={query.isPlaceholderData ? "grid gap-4 opacity-60" : "grid gap-4"}>
          {search && items.length === 0 ? <p className="text-muted-foreground">Nothing matches "{search}".</p> : (
            <WorkItemsTable
              items={items}
              sort={sort}
              onSort={(field) => change({ sort: nextSort(sort, field) })}
              selection={selection}
            />
          )}
          {query.hasNextPage && (
            <Button variant="outline" onClick={() => void query.fetchNextPage()} disabled={query.isFetchingNextPage}>
              {query.isFetchingNextPage ? "Loading…" : "Load more"}
            </Button>
          )}
        </div>
      )}
    </section>
  );
}
