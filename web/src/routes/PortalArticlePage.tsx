import { Link } from "@tanstack/react-router";
import { ApiError } from "@/api/client";
import { useArticle } from "@/api/queries";
import { ArticleView } from "@/knowledge/ArticleView";

export function PortalArticlePage({ id }: { id: string }) {
  const article = useArticle(id);
  return (
    <section className="mx-auto grid max-w-3xl gap-4">
      <Link to="/portal" className="text-sm underline-offset-4 hover:underline">
        ← Back to the portal
      </Link>
      {article.isPending ? (
        <p role="status" className="text-muted-foreground">Loading…</p>
      ) : article.isError ? (
        <p role="alert" className="text-destructive">
          {article.error instanceof ApiError && article.error.status === 404 ? "This article isn't available." : article.error.message}
        </p>
      ) : (
        <ArticleView article={article.data.article} />
      )}
    </section>
  );
}
