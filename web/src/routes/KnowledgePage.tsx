import { Link, useNavigate } from "@tanstack/react-router";
import { useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import {
  useArticle,
  useArticles,
  useArticleTransition,
  useDeleteArticle,
  useKnowledgeCategories,
  useMyPerson,
  useMe,
  useSaveArticle,
  type Article,
  type ArticleStatus,
} from "@/api/queries";
import { Button, buttonVariants } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { ArticleForm } from "@/knowledge/ArticleForm";
import { ArticleList } from "@/knowledge/ArticleList";
import { ArticleView } from "@/knowledge/ArticleView";
import { ArticleWorkItems } from "@/knowledge/ArticleWorkItems";
import { RevisionHistory, RevisionPanel } from "@/knowledge/RevisionPanel";
import { audienceLabel, canEdit, canPublishArticles, canWriteArticles, statusLabel } from "@/knowledge/knowledgeModel";
import { SearchBox } from "@/workItems/SearchBox";
import { PageTitle } from "@/components/ui/PageTitle";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { Select } from "@/components/ui/input";
import { confirmAction } from "@/components/ui/confirm";
import { shipped, t } from "@/i18n/i18n";

const linkButton = buttonVariants();
const statuses: (ArticleStatus | "")[] = ["", "Draft", "InReview", "Published", "Retired"];

function generalError(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : undefined;
  if (error.status === 412) return t("Someone else changed this article. Reload it to see their changes, then try again.");
  return Object.keys(fieldErrors(error)).length === 0 ? error.message : undefined;
}

/** Knowledge base: search, and for writers, drafts and retired articles too. */
export function KnowledgePage() {
  const me = useMe();
  const [q, setQ] = useState("");
  const [status, setStatus] = useState<ArticleStatus | "">("");
  const [category, setCategory] = useState("");
  const categories = useKnowledgeCategories();
  const writer = canWriteArticles(me.data);
  const articles = useArticles(q, status === "" ? undefined : status, { category });
  const items = articles.data?.pages.flatMap((p) => p.items) ?? [];

  return (
    <section className="grid gap-4">
      <div className="flex items-end justify-between gap-4">
        <PageTitle>{t("Knowledge")}</PageTitle>
        {writer && (
          <Link to="/knowledge/new" className={linkButton}>
            {t("New article")}
          </Link>
        )}
      </div>
      <div className="flex flex-wrap items-end gap-4">
        <SearchBox id="kb-search" onSearch={setQ} placeholder={t("Words, \"a phrase\" or -exclude")} />
        <label className="grid gap-1.5 text-sm font-semibold text-label">
          {t("Category")}
          <Select value={category} onChange={(e) => setCategory(e.target.value)}>
            <option value="">{t("Any")}</option>
            {categories.active.map((c) => (
              <option key={c.key} value={c.key}>
                {shipped(c.label)}
              </option>
            ))}
          </Select>
        </label>
        {writer && (
          <label className="grid gap-1.5 text-sm font-semibold text-label">
            {t("Status")}
            <Select value={status} onChange={(e) => setStatus(e.target.value as ArticleStatus | "")}>
              {statuses.map((s) => (
                <option key={s} value={s}>
                  {s === "" ? t("Any") : statusLabel(s)}
                </option>
              ))}
            </Select>
          </label>
        )}
      </div>
      {articles.isError ? (
        <ErrorMessage onRetry={() => void articles.refetch()}>{articles.error.message}</ErrorMessage>
      ) : articles.isPending ? (
        <Loading />
      ) : (
        <>
          <ArticleList articles={items} showState={writer} categoryLabels={categories.labels} />
          {articles.hasNextPage && (
            <Button variant="outline" onClick={() => void articles.fetchNextPage()} disabled={articles.isFetchingNextPage}>
              {articles.isFetchingNextPage ? t("Loading…") : t("Load more")}
            </Button>
          )}
        </>
      )}
    </section>
  );
}

export function NewArticlePage() {
  const navigate = useNavigate();
  const save = useSaveArticle();
  const categories = useKnowledgeCategories();
  return (
    <section className="mx-auto grid max-w-4xl gap-4">
      <PageTitle>{t("New article")}</PageTitle>
      {generalError(save.error) && (
        <p role="alert" className="text-sm text-destructive">
          {generalError(save.error)}
        </p>
      )}
      <Card>
        <ArticleForm
          categories={categories.active}
          submitting={save.isPending}
          serverErrors={fieldErrors(save.error)}
          onSubmit={(request) => save.mutate({ request }, { onSuccess: (article) => void navigate({ to: "/knowledge/$id", params: { id: article.id } }) })}
        />
      </Card>
    </section>
  );
}

function Actions({ article, etag, onEdit }: { article: Article; etag: string | undefined; onEdit: () => void }) {
  const me = useMe();
  const myPerson = useMyPerson();
  const navigate = useNavigate();
  const transition = useArticleTransition();
  const editable = canEdit(article, me.data, myPerson.data?.id);
  const remove = useDeleteArticle();
  const publisher = canPublishArticles(me.data);
  const error = generalError(transition.error) ?? generalError(remove.error);

  return (
    <div className="grid gap-2">
      <div className="flex flex-wrap gap-2">
        {editable && (
          <Button variant="outline" onClick={onEdit}>
            {t("Edit")}
          </Button>
        )}
        {editable && article.status === "Draft" && (
          <Button variant="outline" disabled={transition.isPending} onClick={() => transition.mutate({ id: article.id, etag, to: "submit" })}>
            {t("Submit for review")}
          </Button>
        )}
        {publisher && article.status === "InReview" && (
          <Button variant="outline" disabled={transition.isPending} onClick={() => transition.mutate({ id: article.id, etag, to: "return" })}>
            {t("Return to draft")}
          </Button>
        )}
        {publisher && article.status !== "Published" && (
          <Button disabled={transition.isPending} onClick={() => transition.mutate({ id: article.id, etag, to: "publish" })}>
            {article.status === "Retired" ? t("Restore|article") : t("Publish")}
          </Button>
        )}
        {publisher && article.status === "Published" && (
          <Button variant="outline" disabled={transition.isPending} onClick={() => transition.mutate({ id: article.id, etag, to: "retire" })}>
            {t("Retire|article")}
          </Button>
        )}
        {article.publishedAt == null && editable && (
          <Button
            variant="destructive-outline"
            disabled={remove.isPending}
            onClick={async () => {
              if (!(await confirmAction({ title: t("Delete draft {number}?", { number: article.number }), action: t("Delete draft") }))) return;
              remove.mutate({ id: article.id, etag }, { onSuccess: () => void navigate({ to: "/knowledge" }) });
            }}
          >
            {t("Delete")}
          </Button>
        )}
      </div>
      {error && (
        <p role="alert" className="text-sm text-destructive">
          {error}
        </p>
      )}
    </div>
  );
}

export function ArticlePage({ id }: { id: string }) {
  const article = useArticle(id);
  const save = useSaveArticle();
  const me = useMe();
  const myPerson = useMyPerson();
  const categories = useKnowledgeCategories();
  const [editing, setEditing] = useState(false);

  if (article.isPending) return <Loading />;
  if (article.isError) {
    return (
      <p role="alert" className="text-destructive">
        {article.error instanceof ApiError && article.error.status === 404 ? t("This article doesn't exist or isn't available to you.") : article.error.message}
      </p>
    );
  }

  const { article: current, etag } = article.data;
  return (
    <section className="mx-auto grid max-w-4xl gap-4">
      <p className="text-sm text-muted-foreground">
        {statusLabel(current.status)} · {audienceLabel(current.audience)}
        {current.category ? ` · ${shipped(categories.labels.get(current.category) ?? current.category)}` : ""} · {t("by {name}", { name: current.author.displayName })}
      </p>
      <Actions article={current} etag={etag} onEdit={() => setEditing(true)} />
      {editing ? (
        <>
          {generalError(save.error) && (
            <p role="alert" className="text-sm text-destructive">
              {generalError(save.error)}
            </p>
          )}
          <Card>
            <ArticleForm
              initial={current}
              categories={categories.active}
              submitting={save.isPending}
              serverErrors={fieldErrors(save.error)}
              onSubmit={(request) => save.mutate({ request, existing: { id: current.id, etag } }, { onSuccess: () => setEditing(false) })}
            />
          </Card>
        </>
      ) : (
        <ArticleView article={current} />
      )}
      {canWriteArticles(me.data) && (
        <>
          <RevisionPanel article={current} me={me.data} myPersonId={myPerson.data?.id} />
          <RevisionHistory articleId={current.id} />
        </>
      )}
      <ArticleWorkItems articleId={current.id} />
    </section>
  );
}
