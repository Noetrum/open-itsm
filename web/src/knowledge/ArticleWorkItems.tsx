import { Link } from "@tanstack/react-router";
import { useArticleWorkItems } from "@/api/queries";
import { Card } from "@/components/ui/card";

/** The work items an article helped with, among those the caller may read. */
export function ArticleWorkItems({ articleId }: { articleId: string }) {
  const items = useArticleWorkItems(articleId);
  return (
    <Card className="grid gap-3">
      <h2 className="font-semibold">Linked work items</h2>
      {items.isError ? (
        <p role="alert" className="text-sm text-destructive">
          {items.error.message}
        </p>
      ) : items.isPending ? (
        <p role="status" className="text-sm text-muted-foreground">Loading…</p>
      ) : items.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">No work items you can see are linked.</p>
      ) : (
        <ul className="grid gap-1">
          {items.data.map((w) => (
            <li key={w.id} className="text-sm">
              <Link to="/work-items/$id" params={{ id: w.id }} className="font-mono text-primary underline-offset-4 hover:underline">
                {w.number}
              </Link>{" "}
              {w.title} <span className="text-xs text-muted-foreground">({w.status})</span>
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}
