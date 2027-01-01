import { Link } from "@tanstack/react-router";
import { ApiError } from "@/api/client";
import { useArticle } from "@/api/queries";
import { ArticleView } from "@/knowledge/ArticleView";
import { Loading } from "@/components/ui/states";
import { t } from "@/i18n/i18n";

export function PortalArticlePage({ id }: { id: string }) {
  const article = useArticle(id);
  return (
    <section className="mx-auto grid max-w-3xl gap-4">
      <Link to="/portal" className="text-sm underline-offset-4 hover:underline">
        {t("← Back to the portal")}
      </Link>
      {article.isPending ? (
        <Loading />
      ) : article.isError ? (
        <p role="alert" className="text-destructive">
          {article.error instanceof ApiError && article.error.status === 404 ? t("This article isn't available.") : article.error.message}
        </p>
      ) : (
        <ArticleView article={article.data.article} />
      )}
    </section>
  );
}
