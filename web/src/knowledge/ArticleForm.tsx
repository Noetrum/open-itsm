import { FieldError } from "@/forms/FieldError";
import { invalidProps } from "@/forms/invalidProps";
import { useState } from "react";
import type { Article, ArticleRequest, Choice } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { articleLimits, validateArticle } from "./knowledgeModel";
import { MarkdownBody } from "./MarkdownBody";

const textArea = "min-h-24 w-full rounded-md border bg-background px-3 py-2 text-sm";

/** Title, summary, category, body and audience. New articles start Internal, so nothing reaches the portal by accident. */
export function ArticleForm({
  initial,
  categories = [],
  submitting,
  serverErrors,
  onSubmit,
}: {
  initial?: Article;
  /** Active knowledge categories to offer. */
  categories?: readonly Choice[];
  submitting: boolean;
  serverErrors: Record<string, string>;
  onSubmit: (request: ArticleRequest) => void;
}) {
  const [title, setTitle] = useState(initial?.title ?? "");
  const [summary, setSummary] = useState(initial?.summary ?? "");
  const [body, setBody] = useState(initial?.body ?? "");
  const [audience, setAudience] = useState<"Internal" | "Public">(initial?.audience === "Public" ? "Public" : "Internal");
  const [category, setCategory] = useState(initial?.category ?? "");
  // An article keeps a category that has since been deactivated.
  const offered = category !== "" && !categories.some((c) => c.key === category) ? [...categories, { key: category, label: category }] : categories;
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [preview, setPreview] = useState(false);
  const shown = { ...serverErrors, ...errors };

  return (
    <form
      className="grid gap-4 p-4"
      onSubmit={(e) => {
        e.preventDefault();
        // "" means no category: on an edit it clears the one held.
        const request: ArticleRequest = { title, summary: summary.trim() === "" ? null : summary, body, audience, category };
        const found = validateArticle(request);
        setErrors(found);
        if (Object.keys(found).length === 0) onSubmit(request);
      }}
    >
      <div className="grid gap-1.5">
        <Label htmlFor="article-title">Title</Label>
        <Input id="article-title" value={title} maxLength={articleLimits.title} onChange={(e) => setTitle(e.target.value)} {...invalidProps("article-title", shown.title)} />
        <FieldError id="article-title" message={shown.title} />
      </div>
      <div className="grid gap-1.5">
        <Label htmlFor="article-summary">Summary (optional)</Label>
        <Input id="article-summary" value={summary} maxLength={articleLimits.summary} onChange={(e) => setSummary(e.target.value)} {...invalidProps("article-summary", shown.summary)} />
        <FieldError id="article-summary" message={shown.summary} />
      </div>
      <div className="grid gap-1.5">
        <Label htmlFor="article-category">Category</Label>
        <select id="article-category" {...invalidProps("article-category", shown.category)} className="h-9 rounded-md border bg-background px-2 text-sm" value={category} onChange={(e) => setCategory(e.target.value)}>
          <option value="">None</option>
          {offered.map((c) => (
            <option key={c.key} value={c.key}>
              {c.label}
            </option>
          ))}
        </select>
        <FieldError id="article-category" message={shown.category} />
      </div>
      <div className="grid gap-1.5">
        <div className="flex items-center justify-between gap-2">
          <Label htmlFor="article-body">Body</Label>
          <Button size="sm" variant="ghost" onClick={() => setPreview((p) => !p)}>
            {preview ? "Edit" : "Preview"}
          </Button>
        </div>
        {preview ? (
          <MarkdownBody markdown={body} className="article-body min-h-64 rounded-md border border-border p-3 text-sm leading-relaxed" />
        ) : (
          <textarea
            id="article-body"
            className={`${textArea} min-h-64 font-mono`}
            value={body}
            maxLength={articleLimits.body}
            onChange={(e) => setBody(e.target.value)}
            {...invalidProps("article-body", shown.body, "article-body-hint")}
          />
        )}
        <p id="article-body-hint" className="text-xs text-muted-foreground">
          Markdown: # headings, **bold**, *italic*, lists, `code`, tables and [links](https://example.com). HTML shows as text; images
          aren&apos;t shown.
        </p>
        <FieldError id="article-body" message={shown.body} />
      </div>
      <fieldset className="grid gap-1.5">
        <legend className="text-sm font-medium">Audience</legend>
        <label className="flex items-center gap-2 text-sm">
          <input type="radio" name="audience" checked={audience === "Internal"} onChange={() => setAudience("Internal")} />
          Staff only
        </label>
        <label className="flex items-center gap-2 text-sm">
          <input type="radio" name="audience" checked={audience === "Public"} onChange={() => setAudience("Public")} />
          Everyone, including the self-service portal (once published)
        </label>
      </fieldset>
      <div>
        <Button type="submit" disabled={submitting}>
          {submitting ? "Saving…" : "Save"}
        </Button>
      </div>
    </form>
  );
}
