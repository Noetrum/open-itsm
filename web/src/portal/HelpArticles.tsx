import { useState } from "react";
import { useArticles, useKnowledgeCategories } from "@/api/queries";
import { Select } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { ArticleList } from "@/knowledge/ArticleList";
import { SearchBox } from "@/workItems/SearchBox";

/** Search published help articles before raising a request, optionally within one category. */
export function HelpArticles() {
  const [q, setQ] = useState("");
  const [category, setCategory] = useState("");
  const categories = useKnowledgeCategories();
  const articles = useArticles(q || undefined, undefined, { category });
  const narrowed = q !== "" || category !== "";
  const items = articles.data?.pages.flatMap((p) => p.items).slice(0, narrowed ? undefined : 5) ?? [];
  return (
    <div className="grid gap-3">
      <h2 className="text-lg font-semibold">Help articles</h2>
      <div className="flex flex-wrap items-end gap-3">
        <SearchBox id="help-search" label="Search help" onSearch={setQ} placeholder="What do you need help with?" />
        {categories.active.length > 0 && (
          <div className="grid gap-1.5">
            <Label htmlFor="help-category">Category</Label>
            <Select id="help-category" value={category} onChange={(e) => setCategory(e.target.value)}>
              <option value="">All</option>
              {categories.active.map((c) => (
                <option key={c.key} value={c.key}>
                  {c.label}
                </option>
              ))}
            </Select>
          </div>
        )}
      </div>
      {articles.isError ? (
        <p role="alert" className="text-destructive">
          {articles.error.message}
        </p>
      ) : articles.isPending ? (
        <p role="status" className="text-muted-foreground">Loading…</p>
      ) : (
        <ArticleList articles={items} portal categoryLabels={category === "" ? categories.labels : undefined} />
      )}
    </div>
  );
}
