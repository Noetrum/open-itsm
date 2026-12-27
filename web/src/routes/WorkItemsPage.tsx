import { useState } from "react";
import { exportWorkItems, useDeleteView, useMyPerson, useSavedViews, useSaveView, useWorkItems, type SavedView } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Label } from "@/components/ui/label";
import { Input, Select } from "@/components/ui/input";
import { QueryBuilder } from "@/search/QueryBuilder";
import { NewWorkItemMenu } from "@/workItems/NewWorkItemMenu";
import { SearchBox } from "@/workItems/SearchBox";
import { buildFilter, coreTypeOptions, emptyCriteria, filterToSave, parseFilter, priorities, updatedOptions, viewNameMaxLength, type ViewCriteria } from "@/workItems/viewFilter";
import { stateCategories } from "./filters";
import { WorkItemsTable } from "./WorkItemsTable";

/** Downloads the list as filtered and searched now, as CSV. */
function ExportButton({ filter, search }: { filter: string | undefined; search: string | undefined }) {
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
          exportWorkItems(filter, search)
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

export function WorkItemsPage() {
  const me = useMyPerson();
  const meId = me.data?.id;
  const views = useSavedViews();
  const saveView = useSaveView();
  const deleteView = useDeleteView();

  const [criteria, setCriteria] = useState<ViewCriteria>(emptyCriteria);
  const [search, setSearch] = useState("");
  // What advanced search last ran, or a saved view the simple controls can't show. It replaces their criteria.
  const [customFilter, setCustomFilter] = useState<string | null>(null);
  const [advanced, setAdvanced] = useState(false);
  const [viewId, setViewId] = useState("");
  const [searchKey, setSearchKey] = useState(0);
  const [naming, setNaming] = useState(false);
  const [name, setName] = useState("");

  const filter = customFilter ?? buildFilter(criteria, meId);
  const query = useWorkItems(filter, search || undefined);
  const items = query.data?.pages.flatMap((page) => page.items) ?? [];
  const selected = views.data?.find((v) => v.id === viewId);
  const savedFilter = customFilter ?? filterToSave(criteria, meId);
  const changed = selected !== undefined && (savedFilter !== selected.filter || (search || null) !== (selected.search ?? null));
  const mutationError = saveView.error ?? deleteView.error;

  function update(patch: Partial<ViewCriteria>) {
    setCustomFilter(null);
    setCriteria((current) => ({ ...current, ...patch }));
  }

  function apply(view: SavedView | undefined) {
    saveView.reset();
    deleteView.reset();
    setViewId(view?.id ?? "");
    const parsed = view ? parseFilter(view.filter, meId) : emptyCriteria;
    setCriteria(parsed ?? emptyCriteria);
    setCustomFilter(view && parsed === null ? view.filter : null);
    setAdvanced(view !== undefined && parsed === null);
    setSearch(view?.search ?? "");
    setSearchKey((k) => k + 1);
  }

  function showSimple() {
    setCriteria(parseFilter(savedFilter, meId) ?? emptyCriteria);
    setCustomFilter(null);
    setAdvanced(false);
  }

  function saveAs() {
    saveView.mutate(
      { body: { name: name.trim(), filter: savedFilter, search: search || null } },
      {
        onSuccess: (view) => {
          setViewId(view.id);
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
          <SearchBox key={searchKey} initial={search} onSearch={setSearch} />
          <ExportButton filter={filter} search={search || undefined} />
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

        <div className="flex flex-wrap items-end gap-2">
          <Button variant="outline" aria-expanded={advanced} onClick={advanced ? showSimple : () => setAdvanced(true)}>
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
            <Button variant="outline" disabled={saveView.isPending} onClick={() => saveView.mutate({ id: selected.id, body: { name: selected.name, filter: savedFilter, search: search || null } })}>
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
          <QueryBuilder key={viewId} initial={savedFilter} onSearch={setCustomFilter} />
          <p className="text-xs text-muted-foreground">
            Saving a view or exporting uses the search you last ran.
            {parseFilter(savedFilter, meId) === null && " Going back to the simple filters clears it, because they can't show it."}
          </p>
        </div>
      )}
      {mutationError && (
        <p role="alert" className="text-destructive">
          {mutationError.message}
        </p>
      )}

      {query.isPending ? (
        <p role="status" className="text-muted-foreground">Loading…</p>
      ) : query.isError ? (
        <p role="alert" className="text-destructive">
          {query.error.message}
        </p>
      ) : (
        <>
          {search && items.length === 0 ? <p className="text-muted-foreground">Nothing matches "{search}".</p> : <WorkItemsTable items={items} />}
          {query.hasNextPage && (
            <Button variant="outline" onClick={() => void query.fetchNextPage()} disabled={query.isFetchingNextPage}>
              {query.isFetchingNextPage ? "Loading…" : "Load more"}
            </Button>
          )}
        </>
      )}
    </section>
  );
}
