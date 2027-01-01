import { useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useArticleRevision, useArticleRevisions, useChangeRevision, useKnowledgeCategories, type Article } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { ArticleForm } from "./ArticleForm";
import { canChangeRevision, canPublishArticles, statusLabel } from "./knowledgeModel";
import { MarkdownBody } from "@/markdown/MarkdownBody";
import { ErrorMessage } from "@/components/ui/states";
import { confirmAction } from "@/components/ui/confirm";
import { locale, t } from "@/i18n/i18n";

type Me = { permissions: readonly { permission: string }[] } | undefined;

const dateFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium", timeStyle: "short" });

function problem(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : undefined;
  if (error.status === 412) return t("Someone else changed these changes. Reload to see theirs, then try again.");
  return Object.keys(fieldErrors(error)).length === 0 ? error.message : undefined;
}

/**
 * Pending changes to a published article: readers keep seeing the live text until a knowledge manager publishes them.
 * Writers start them, the author (or a manager) edits and submits them, and a manager publishes or returns them.
 */
export function RevisionPanel({ article, me, myPersonId }: { article: Article; me: Me; myPersonId: string | undefined }) {
  const open = useArticleRevision(article.id, article.openRevisionId);
  const change = useChangeRevision(article.id);
  const categories = useKnowledgeCategories();
  const [editing, setEditing] = useState(false);
  const publisher = canPublishArticles(me);
  const error = problem(change.error);

  if (article.status !== "Published") return null;

  if (article.openRevisionId === null) {
    return (
      <div className="grid gap-2">
        <div>
          <Button variant="outline" disabled={change.isPending} onClick={() => change.mutate({ action: "start" })}>
            {t("Propose changes")}
          </Button>
        </div>
        {error && (
          <p role="alert" className="text-sm text-destructive">
            {error}
          </p>
        )}
      </div>
    );
  }

  if (open.isPending) return <p className="text-sm text-muted-foreground">{t("Loading changes…")}</p>;
  if (open.isError) {
    return (
      <ErrorMessage onRetry={() => void open.refetch()}>{open.error.message}</ErrorMessage>
    );
  }

  const { revision, etag } = open.data;
  const mine = canChangeRevision(revision, me, myPersonId);
  const act = (action: "submit" | "return" | "publish" | "discard") => change.mutate({ action, revisionId: revision.id, etag });

  return (
    <Card className="grid gap-3 border-amber-300 bg-amber-50/60 dark:border-amber-700/60 dark:bg-amber-950/30">
      <div className="flex flex-wrap items-center gap-2">
        <CardTitle>{t("Pending changes")}</CardTitle>
        <span className="text-sm text-muted-foreground">
          {t("Revision {number}", { number: revision.number })} · {statusLabel(revision.status)} · {t("by {name}", { name: revision.author.displayName })} · {t("readers still see the live version")}
        </span>
      </div>
      <div className="flex flex-wrap gap-2">
        {mine && !editing && (
          <Button size="sm" variant="outline" onClick={() => setEditing(true)}>
            {t("Edit changes")}
          </Button>
        )}
        {mine && revision.status === "Draft" && (
          <Button size="sm" variant="outline" disabled={change.isPending} onClick={() => act("submit")}>
            {t("Submit for review")}
          </Button>
        )}
        {publisher && revision.status === "InReview" && (
          <Button size="sm" variant="outline" disabled={change.isPending} onClick={() => act("return")}>
            {t("Return to draft")}
          </Button>
        )}
        {publisher && (
          <Button size="sm" disabled={change.isPending} onClick={() => act("publish")}>
            {t("Publish changes")}
          </Button>
        )}
        {mine && (
          <Button
            size="sm"
            variant="ghost"
            disabled={change.isPending}
            onClick={async () => {
              if (await confirmAction({ title: t("Discard revision {number}?", { number: revision.number }), action: t("Discard revision") })) act("discard");
            }}
          >
            {t("Discard")}
          </Button>
        )}
      </div>
      {error && (
        <p role="alert" className="text-sm text-destructive">
          {error}
        </p>
      )}
      {editing ? (
        <div className="rounded-md border border-border bg-background">
          <ArticleForm
            initial={{ ...article, title: revision.title, summary: revision.summary, body: revision.body, audience: revision.audience, category: revision.category }}
            categories={categories.active}
            submitting={change.isPending}
            serverErrors={fieldErrors(change.error)}
            onSubmit={(request) => change.mutate({ action: "save", revisionId: revision.id, etag, request }, { onSuccess: () => setEditing(false) })}
          />
        </div>
      ) : (
        <div className="grid gap-1 rounded-md border border-border bg-background p-3">
          <p className="font-medium">{revision.title}</p>
          {revision.summary && <p className="text-sm text-muted-foreground">{revision.summary}</p>}
          <MarkdownBody markdown={revision.body} className="article-body break-words text-sm leading-relaxed" />
        </div>
      )}
    </Card>
  );
}

/** When the article's text went live, newest first. */
export function RevisionHistory({ articleId }: { articleId: string }) {
  const revisions = useArticleRevisions(articleId);
  const published = (revisions.data ?? []).filter((r) => r.status === "Published");
  if (published.length === 0) return null;
  return (
    <details className="text-sm">
      <summary className="cursor-pointer text-muted-foreground">{t("History ({count})", { count: published.length })}</summary>
      <ol className="mt-2 grid gap-1">
        {published.map((r) => (
          <li key={r.id}>
            {t("Revision {number}: {title} — published {when}, written by {name}", { number: r.number, title: r.title, when: r.publishedAt ? dateFormat.format(new Date(r.publishedAt)) : "", name: r.author.displayName })}
          </li>
        ))}
      </ol>
    </details>
  );
}
