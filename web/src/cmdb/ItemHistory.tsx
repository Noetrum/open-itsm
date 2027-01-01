import { useItemHistory } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { ErrorMessage, Loading } from "@/components/ui/states";
import type { Field } from "@/forms/formRules";
import { Timeline } from "@/workItems/Timeline";
import { t } from "@/i18n/i18n";

/** Who changed which fields of a configuration item, newest first. */
export function ItemHistory({ id, fields }: { id: string; fields: readonly Field[] }) {
  const history = useItemHistory(id);
  return (
    <Card className="grid gap-3">
      <CardTitle>{t("History")}</CardTitle>
      {history.isError ? (
        <ErrorMessage onRetry={() => void history.refetch()}>{history.error.message}</ErrorMessage>
      ) : history.isPending ? (
        <Loading />
      ) : (
        <>
          <Timeline entries={history.data.entries} fields={fields} empty={t("No changes are recorded.")} />
          {history.hasNextPage && (
            <Button variant="outline" className="justify-self-start" onClick={() => void history.fetchNextPage()} disabled={history.isFetchingNextPage}>
              {history.isFetchingNextPage ? t("Loading…") : t("Load older")}
            </Button>
          )}
        </>
      )}
    </Card>
  );
}
