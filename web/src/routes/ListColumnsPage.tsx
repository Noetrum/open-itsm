import { useState } from "react";
import { useChooseDefaultListColumns, useListColumns, useTypes, type ListKind } from "@/api/queries";
import { PageTitle } from "@/components/ui/PageTitle";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { HelpLink } from "@/help/HelpLink";
import { ColumnsPanel } from "@/listColumns/ColumnsMenu";
import { ciColumns, shownColumns, workItemColumns, type ListColumnSet } from "@/listColumns/listColumns";

/** Which columns each list shows people who haven't chosen their own. */
export function ListColumnsPage() {
  const columns = useListColumns();
  return (
    <section className="mx-auto grid max-w-3xl gap-4">
      <div>
        <PageTitle>
          List columns <HelpLink topic="listColumns" />
        </PageTitle>
        <p className="text-sm text-muted-foreground">What the lists show everyone who hasn&apos;t chosen their own columns. People can still change theirs with Columns above a list.</p>
      </div>
      {columns.isError ? (
        <ErrorMessage onRetry={() => void columns.refetch()}>{columns.error.message}</ErrorMessage>
      ) : columns.isPending ? (
        <Loading />
      ) : (
        <>
          <DefaultColumns title="Work items" list="WorkItems" family="WorkItem" set={workItemColumns} saved={columns.data.defaults.workItems} />
          <DefaultColumns title="Configuration items" list="ConfigurationItems" family="ConfigurationItem" set={ciColumns} saved={columns.data.defaults.configurationItems} />
        </>
      )}
    </section>
  );
}

interface DefaultColumnsProps {
  title: string;
  list: ListKind;
  family: string;
  set: ListColumnSet;
  /** Null while the list has the columns that come with the app. */
  saved: readonly string[] | null;
}

function DefaultColumns({ title, list, family, set, saved }: DefaultColumnsProps) {
  const types = useTypes();
  const save = useChooseDefaultListColumns();
  // Undefined until something is changed; null for the columns that come with the app.
  const [draft, setDraft] = useState<readonly string[] | null>();
  const chosen = draft === undefined ? saved : draft;
  const columns = shownColumns(set, chosen);
  const changed = columns.join() !== shownColumns(set, saved).join() || (chosen === null) !== (saved === null);

  return (
    <Card role="group" aria-label={title} className="grid gap-3">
      <h2 className="font-semibold">{title}</h2>
      <ColumnsPanel
        set={set}
        columns={columns}
        typeKeys={(types.data ?? []).filter((t) => t.family === family).map((t) => t.key)}
        hint="Offers the fields of every type. A field that an item's type doesn't have shows as —."
        resetLabel="Use the standard columns"
        onChange={setDraft}
        error={save.error?.message}
      />
      <div className="flex gap-2">
        <Button disabled={!changed || save.isPending} onClick={() => save.mutate({ list, columns: chosen }, { onSuccess: () => setDraft(undefined) })}>
          Save for everyone
        </Button>
        {changed && (
          <Button variant="ghost" onClick={() => setDraft(undefined)}>
            Cancel
          </Button>
        )}
      </div>
    </Card>
  );
}
