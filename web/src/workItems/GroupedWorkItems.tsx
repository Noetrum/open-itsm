import { useId, useState } from "react";
import { useWorkItemGroups, useWorkItems, type WorkItemGroup } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { WorkItemsTable } from "@/routes/WorkItemsTable";
import { listError, nothingMatches } from "@/search/searchText";
import { combineFilters, lastOpenGroups, rememberOpenGroups, type GroupField, type SortField } from "./listSearch";
import { stateName } from "@/routes/filters";
import { StatusBadge } from "./WorkItemBadges";
import { ErrorMessage } from "@/components/ui/states";
import { plural, shipped, t } from "@/i18n/i18n";

type TableProps = Pick<React.ComponentProps<typeof WorkItemsTable>, "columns" | "sort" | "onSort" | "selection">;

interface GroupedWorkItemsProps extends TableProps {
  by: GroupField;
  filter: string | undefined;
  search: string | undefined;
  onSort: (field: SortField) => void;
}

const keyOf = (group: WorkItemGroup) => group.value ?? "";

function GroupItems({ filter, search, name, ...table }: TableProps & { filter: string; search: string | undefined; name: string }) {
  const query = useWorkItems(filter, search, { sort: table.sort, keepPrevious: true });
  if (query.isPending) {
    return (
      <p role="status" className="text-muted-foreground">
        {t("Loading…")}
      </p>
    );
  }

  if (query.isError) {
    return (
      <ErrorMessage onRetry={() => void query.refetch()}>{listError(query.error)}</ErrorMessage>
    );
  }

  return (
    <>
      <WorkItemsTable items={query.data.pages.flatMap((page) => page.items)} {...table} tickAllLabel={t("Select every work item shown in {name}", { name })} />
      {query.hasNextPage && (
        <Button variant="outline" onClick={() => void query.fetchNextPage()} disabled={query.isFetchingNextPage}>
          {query.isFetchingNextPage ? t("Loading…") : t("Load more in {name}", { name })}
        </Button>
      )}
    </>
  );
}

/** The server names what has no value in English, and the rest as it's configured. */
function groupName(by: GroupField, { value, label }: WorkItemGroup): string {
  if (by === "stateCategory") return stateName(label);
  if (by === "status" || by === "typeKey") return shipped(label);
  if (value !== null) return label;
  return by === "assigneeId" ? t("Unassigned") : t("No group");
}

function GroupSection({ by, group, open, onToggle, filter, search, ...table }: TableProps & { by: GroupField; group: WorkItemGroup; open: boolean; onToggle: () => void; filter: string | undefined; search: string | undefined }) {
  const id = useId();
  const name = groupName(by, group);
  return (
    <section className="grid min-w-0 gap-3">
      <h2>
        <button
          type="button"
          aria-expanded={open}
          aria-controls={open ? id : undefined}
          onClick={onToggle}
          className="flex w-full items-center gap-2 rounded-md border bg-muted/40 px-3 py-2 text-left font-medium hover:bg-muted focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary"
        >
          <span aria-hidden="true">{open ? "▾" : "▸"}</span>
          {group.stateCategory ? <StatusBadge label={name} stateCategory={group.stateCategory} /> : name}{" "}
          <span className="text-sm font-normal text-muted-foreground">
            {plural(group.count, "{count} work item", "{count} work items")}
          </span>
        </button>
      </h2>
      {open && (
        <div id={id} className="grid min-w-0 grid-cols-1 gap-3">
          <GroupItems {...table} name={name} filter={combineFilters(filter, group.filter)} search={search} />
        </div>
      )}
    </section>
  );
}

/** The work item list split by a field. Each group loads its own items when opened. */
export function GroupedWorkItems({ by, filter, search, ...table }: GroupedWorkItemsProps) {
  const listKey = JSON.stringify([by, filter, search]);
  const [opened, setOpened] = useState(lastOpenGroups);
  const open = opened.on === listKey ? opened.values : new Set<string>();
  const query = useWorkItemGroups(by, filter, search);

  function show(values: ReadonlySet<string>) {
    const next = { on: listKey, values };
    rememberOpenGroups(next);
    setOpened(next);
  }

  function toggle(value: string) {
    const values = new Set(open);
    if (!values.delete(value)) values.add(value);
    show(values);
  }

  if (query.isPending) {
    return (
      <p role="status" className="text-muted-foreground">
        {t("Loading…")}
      </p>
    );
  }

  if (query.isError) {
    return (
      <ErrorMessage onRetry={() => void query.refetch()}>{listError(query.error)}</ErrorMessage>
    );
  }

  const { groups, groupCount, total } = query.data;
  if (groups.length === 0) return <p className="text-muted-foreground">{search ? nothingMatches(search) : t("No work items.")}</p>;
  return (
    <div className="grid grid-cols-1 gap-3">
      <p className="text-sm text-muted-foreground">
        {t("{items} in {groups}.", { items: plural(total, "{count} work item", "{count} work items"), groups: plural(groupCount, "{count} group", "{count} groups") })}
        {groupCount > groups.length && ` ${t("The {count} largest are shown: narrow the filters to see the others.", { count: groups.length })}`}
      </p>
      {groups.map((group) => (
        <GroupSection key={keyOf(group)} {...table} by={by} group={group} open={open.has(keyOf(group))} onToggle={() => toggle(keyOf(group))} filter={filter} search={search} />
      ))}
    </div>
  );
}
