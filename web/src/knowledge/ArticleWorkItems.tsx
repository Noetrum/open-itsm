import { stateName } from "@/routes/filters";
import { Link } from "@tanstack/react-router";
import { useArticleWorkItems } from "@/api/queries";
import { Card, CardTitle } from "@/components/ui/card";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { t } from "@/i18n/i18n";

/** The work items an article helped with, among those the caller may read. */
export function ArticleWorkItems({ articleId }: { articleId: string }) {
  const items = useArticleWorkItems(articleId);
  return (
    <Card className="grid gap-3">
      <CardTitle>{t("Linked work items")}</CardTitle>
      {items.isError ? (
        <ErrorMessage onRetry={() => void items.refetch()}>{items.error.message}</ErrorMessage>
      ) : items.isPending ? (
        <Loading />
      ) : items.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t("No work items you can see are linked.")}</p>
      ) : (
        <ul className="grid gap-1">
          {items.data.map((w) => (
            <li key={w.id} className="text-sm">
              <Link to="/work-items/$id" params={{ id: w.id }} className="font-mono text-primary underline-offset-4 hover:underline">
                {w.number}
              </Link>{" "}
              {w.title} <span className="text-xs text-muted-foreground">({stateName(w.stateCategory)})</span>
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}
