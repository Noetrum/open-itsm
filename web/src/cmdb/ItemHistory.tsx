import { useItemHistory } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { ErrorMessage, Loading } from "@/components/ui/states";
import type { Field } from "@/forms/formRules";
import { Timeline } from "@/workItems/Timeline";

/** Who changed which fields of a configuration item, newest first. */
export function ItemHistory({ id, fields }: { id: string; fields: readonly Field[] }) {
  const history = useItemHistory(id);
  return (
    <Card className="grid gap-3">
      <h2 className="font-semibold">History</h2>
      {history.isError ? (
        <ErrorMessage onRetry={() => void history.refetch()}>{history.error.message}</ErrorMessage>
      ) : history.isPending ? (
        <Loading />
      ) : (
        <>
          <Timeline entries={history.data.entries} fields={fields} empty="No changes are recorded." />
          {history.hasNextPage && (
            <Button variant="outline" className="justify-self-start" onClick={() => void history.fetchNextPage()} disabled={history.isFetchingNextPage}>
              {history.isFetchingNextPage ? "Loading…" : "Load older"}
            </Button>
          )}
        </>
      )}
    </Card>
  );
}
