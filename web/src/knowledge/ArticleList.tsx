import { Link } from "@tanstack/react-router";
import type { ArticleSummary } from "@/api/queries";
import { audienceLabel, statusLabel } from "./knowledgeModel";

/** Article titles with their summaries. In the portal they link to the portal's article page. */
export function ArticleList({
  articles,
  portal = false,
  showState = false,
  categoryLabels,
}: {
  articles: readonly ArticleSummary[];
  portal?: boolean;
  showState?: boolean;
  /** Labels of knowledge categories by key; categories show when given. */
  categoryLabels?: ReadonlyMap<string, string>;
}) {
  if (articles.length === 0) return <p className="text-sm text-muted-foreground">No articles found.</p>;
  return (
    <ul className="grid gap-3">
      {articles.map((a) => (
        <li key={a.id} className="grid gap-0.5">
          <Link
            to={portal ? "/portal/articles/$id" : "/knowledge/$id"}
            params={{ id: a.id }}
            className="font-medium underline-offset-4 hover:underline"
          >
            {a.title}
          </Link>
          {a.summary && <p className="text-sm text-muted-foreground">{a.summary}</p>}
          {categoryLabels && a.category && <p className="text-xs text-muted-foreground">{categoryLabels.get(a.category) ?? a.category}</p>}
          {showState && (
            <p className="text-xs text-muted-foreground">
              {a.number} · {statusLabel(a.status)} · {audienceLabel(a.audience)}
            </p>
          )}
        </li>
      ))}
    </ul>
  );
}
