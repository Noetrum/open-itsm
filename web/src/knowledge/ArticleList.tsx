import { Link } from "@tanstack/react-router";
import type { ArticleSummary } from "@/api/queries";
import { Badge } from "@/components/ui/badge";
import { audienceLabel, statusLabel, statusTone } from "./knowledgeModel";
import { EmptyState } from "@/components/ui/states";
import { BookOpen } from "lucide-react";
import { shipped, t } from "@/i18n/i18n";

/** Articles as cards with their summaries. In the portal they link to the portal's article page. */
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
  if (articles.length === 0) return <EmptyState icon={BookOpen}>{t("No articles found.")}</EmptyState>;
  return (
    <ul className="grid gap-3 md:grid-cols-2">
      {articles.map((a) => (
        <li
          key={a.id}
          className="relative flex flex-col gap-2 rounded-md border border-l-4 border-border border-l-primary/40 bg-background p-4 shadow-sm transition-colors focus-within:border-primary hover:border-primary"
        >
          {/* The link covers the whole card. */}
          <Link to={portal ? "/portal/articles/$id" : "/knowledge/$id"} params={{ id: a.id }} className="font-medium after:absolute after:inset-0">
            {a.title}
          </Link>
          {a.summary && <p className="text-sm text-muted-foreground">{a.summary}</p>}
          <div className="mt-auto flex flex-wrap items-center gap-2 text-xs text-muted-foreground empty:hidden">
            {categoryLabels && a.category && <Badge tone="accent">{shipped(categoryLabels.get(a.category) ?? a.category)}</Badge>}
            {showState && (
              <>
                <Badge tone={statusTone(a.status)}>{statusLabel(a.status)}</Badge>
                <span>
                  {a.number} · {audienceLabel(a.audience)}
                </span>
              </>
            )}
          </div>
        </li>
      ))}
    </ul>
  );
}
