import { useState } from "react";
import { useArticles } from "@/api/queries";
import { ArticleList } from "@/knowledge/ArticleList";
import { SearchBox } from "@/workItems/SearchBox";

/** Search published help articles before raising a request. Only searches once asked, to keep the portal light. */
export function HelpArticles() {
  const [q, setQ] = useState("");
  const articles = useArticles(q || undefined);
  const items = articles.data?.pages.flatMap((p) => p.items).slice(0, q ? undefined : 5) ?? [];
  return (
    <div className="grid gap-3">
      <h2 className="text-lg font-semibold">Help articles</h2>
      <SearchBox id="help-search" label="Search help" onSearch={setQ} placeholder="What do you need help with?" />
      {articles.isError ? (
        <p role="alert" className="text-destructive">
          {articles.error.message}
        </p>
      ) : articles.isPending ? (
        <p className="text-muted-foreground">Loading…</p>
      ) : (
        <ArticleList articles={items} portal />
      )}
    </div>
  );
}
