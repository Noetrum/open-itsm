import { Link } from "@tanstack/react-router";
import { useState } from "react";
import { useWorkItems } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Label } from "@/components/ui/label";
import { Select } from "@/components/ui/input";
import { SearchBox } from "@/workItems/SearchBox";
import { stateCategories, stateFilter } from "./filters";
import { WorkItemsTable } from "./WorkItemsTable";

export function WorkItemsPage() {
  const [category, setCategory] = useState("");
  const [search, setSearch] = useState("");
  const query = useWorkItems(stateFilter(category), search || undefined);
  const items = query.data?.pages.flatMap((page) => page.items) ?? [];

  return (
    <section className="grid gap-4">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <h1 className="text-xl font-semibold">Work items</h1>
        <div className="flex flex-wrap items-end gap-3">
          <SearchBox onSearch={setSearch} />
          <div className="grid gap-1.5">
            <Label htmlFor="state">State</Label>
            <Select id="state" value={category} onChange={(e) => setCategory(e.target.value)}>
              <option value="">All</option>
              {stateCategories.map((c) => (
                <option key={c} value={c}>
                  {c}
                </option>
              ))}
            </Select>
          </div>
          <Link to="/work-items/new" search={{ type: "incident" }} className="inline-flex h-9 items-center rounded-md bg-primary px-4 text-sm font-medium text-primary-foreground">
            New incident
          </Link>
        </div>
      </div>

      {query.isPending ? (
        <p className="text-muted-foreground">Loading…</p>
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
