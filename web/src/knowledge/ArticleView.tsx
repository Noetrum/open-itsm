import { Printer } from "lucide-react";
import type { Article } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { MarkdownBody } from "@/markdown/MarkdownBody";
import { PageTitle } from "@/components/ui/PageTitle";
import { locale, t } from "@/i18n/i18n";
import { statusLabel } from "./knowledgeModel";

/**
 * An article's text. The body is Markdown, rendered to sanitized HTML (see renderMarkdown). On paper it's all there is of the page
 * (`print-only-this` in index.css), however printing was started.
 */
export function ArticleView({ article }: { article: Article }) {
  return (
    <article className="print-only-this grid gap-3">
      <div className="flex items-start justify-between gap-4">
        <div className="min-w-0">
          <p className="font-mono text-xs text-muted-foreground">
            {article.number}
            {/* A printed draft has to say so, as nothing around it does. */}
            {article.status !== "Published" && <span className="hidden print:inline"> · {statusLabel(article.status)}</span>}
          </p>
          <PageTitle>{article.title}</PageTitle>
          {article.summary && <p className="text-muted-foreground">{article.summary}</p>}
        </div>
        <Button variant="outline" size="sm" className="shrink-0 print:hidden" onClick={() => window.print()}>
          <Printer aria-hidden="true" />
          {t("Print")}
        </Button>
      </div>
      <MarkdownBody markdown={article.body} className="article-body break-words text-sm leading-relaxed" />
      <p className="text-xs text-muted-foreground">
        {t("Updated {when}", { when: new Date(article.updatedAt).toLocaleDateString(locale()) })}
        <span className="hidden print:inline"> · {window.location.origin + window.location.pathname}</span>
      </p>
    </article>
  );
}
