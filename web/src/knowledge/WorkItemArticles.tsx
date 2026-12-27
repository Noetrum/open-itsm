import { Link } from "@tanstack/react-router";
import { useState } from "react";
import { useArticles, useLinkArticle, useWorkItemArticles, type ArticleSummary } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { SearchBox } from "@/workItems/SearchBox";
import { statusLabel } from "./knowledgeModel";

/** Finds an article by its words. Retired articles and `exclude` aren't offered. */
function ArticlePicker({ id, onPick, exclude, busy }: { id: string; onPick: (article: ArticleSummary) => void; exclude: readonly string[]; busy: boolean }) {
  const [q, setQ] = useState("");
  const found = useArticles(q, undefined, { enabled: q !== "" });
  const articles = (found.data?.pages.flatMap((p) => p.items) ?? []).filter((a) => a.status !== "Retired" && !exclude.includes(a.id)).slice(0, 10);

  return (
    <div className="grid gap-2">
      <SearchBox id={id} label="Find an article" onSearch={setQ} placeholder="Words from the title or text" />
      {q !== "" &&
        (found.isError ? (
          <p role="alert" className="text-sm text-destructive">
            {found.error.message}
          </p>
        ) : found.isPending ? (
          <p className="text-sm text-muted-foreground">Searching…</p>
        ) : articles.length === 0 ? (
          <p className="text-sm text-muted-foreground">No matching articles.</p>
        ) : (
          <ul className="grid gap-1">
            {articles.map((article) => (
              <li key={article.id} className="flex items-center justify-between gap-2 text-sm">
                <span>
                  {article.title} <span className="text-xs text-muted-foreground">({article.number})</span>
                </span>
                <Button size="sm" variant="outline" disabled={busy} onClick={() => onPick(article)}>
                  Select
                </Button>
              </li>
            ))}
          </ul>
        ))}
    </div>
  );
}

/**
 * Knowledge articles that help with a work item. Linking needs edit rights on the work item; the API decides, and
 * lists only the articles the caller may read. In the portal it's the requester's read-only "might help" list.
 */
export function WorkItemArticles({ workItemId, canEdit, portal = false }: { workItemId: string; canEdit: boolean; portal?: boolean }) {
  const articles = useWorkItemArticles(workItemId);
  const link = useLinkArticle(workItemId);
  const [adding, setAdding] = useState(false);
  const editable = canEdit && !portal;

  // Requesters only see the panel when there's something to read.
  if (portal && (!articles.data || articles.data.length === 0)) return null;

  return (
    <Card className="grid gap-3">
      <div className="flex items-center justify-between gap-2">
        <h2 className="font-semibold">{portal ? "Articles that may help" : "Knowledge"}</h2>
        {editable && !adding && (
          <Button size="sm" variant="outline" onClick={() => setAdding(true)}>
            Add
          </Button>
        )}
      </div>
      {articles.isError ? (
        <p role="alert" className="text-sm text-destructive">
          {articles.error.message}
        </p>
      ) : articles.isPending ? (
        <p role="status" className="text-sm text-muted-foreground">Loading…</p>
      ) : articles.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">No articles linked.</p>
      ) : (
        <ul className="grid gap-1">
          {articles.data.map((article) => (
            <li key={article.id} className="flex items-center justify-between gap-2 text-sm">
              <span>
                <Link to={portal ? "/portal/articles/$id" : "/knowledge/$id"} params={{ id: article.id }} className="underline-offset-4 hover:underline">
                  {article.title}
                </Link>{" "}
                <span className="text-xs text-muted-foreground">
                  ({article.number}
                  {!portal && article.status !== "Published" ? `, ${statusLabel(article.status)}` : ""})
                </span>
              </span>
              {editable && (
                <Button size="sm" variant="ghost" disabled={link.isPending} onClick={() => link.mutate({ articleId: article.id, link: false })}>
                  Remove
                </Button>
              )}
            </li>
          ))}
        </ul>
      )}
      {adding && (
        <ArticlePicker
          id={`article-picker-${workItemId}`}
          busy={link.isPending}
          exclude={articles.data?.map((a) => a.id) ?? []}
          onPick={(article) => link.mutate({ articleId: article.id, link: true }, { onSuccess: () => setAdding(false) })}
        />
      )}
      {link.isError && (
        <p role="alert" className="text-sm text-destructive">
          {link.error.message}
        </p>
      )}
    </Card>
  );
}
