import { FileText, PenLine, Users } from "lucide-react";
import { FormActions } from "@/forms/FormActions";
import { FormSection } from "@/forms/FormSection";
import { FieldError } from "@/forms/FieldError";
import { invalidProps } from "@/forms/invalidProps";
import { useState } from "react";
import type { Article, ArticleRequest, Choice } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Input, Select } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { articleLimits, validateArticle } from "./knowledgeModel";
import { MarkdownEditor } from "@/markdown/MarkdownEditor";
import { shipped, t } from "@/i18n/i18n";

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
  const shown = { ...serverErrors, ...errors };

  return (
    <form
      className="grid gap-4"
      onSubmit={(e) => {
        e.preventDefault();
        // "" means no category: on an edit it clears the one held.
        const request: ArticleRequest = { title, summary: summary.trim() === "" ? null : summary, body, audience, category };
        const found = validateArticle(request);
        setErrors(found);
        if (Object.keys(found).length === 0) onSubmit(request);
      }}
    >
      <FormSection title={t("Basics")} icon={FileText}>
        <div className="grid gap-1.5">
          <Label htmlFor="article-title">{t("Title")}</Label>
          <Input id="article-title" value={title} maxLength={articleLimits.title} onChange={(e) => setTitle(e.target.value)} {...invalidProps("article-title", shown.title)} />
          <FieldError id="article-title" message={shown.title} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="article-summary">{t("Summary (optional)")}</Label>
          <Input id="article-summary" value={summary} maxLength={articleLimits.summary} onChange={(e) => setSummary(e.target.value)} {...invalidProps("article-summary", shown.summary)} />
          <FieldError id="article-summary" message={shown.summary} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="article-category">{t("Category")}</Label>
          <Select id="article-category" {...invalidProps("article-category", shown.category)} value={category} onChange={(e) => setCategory(e.target.value)}>
            <option value="">{t("None")}</option>
            {offered.map((c) => (
              <option key={c.key} value={c.key}>
                {shipped(c.label)}
              </option>
            ))}
          </Select>
          <FieldError id="article-category" message={shown.category} />
        </div>
      </FormSection>
      <FormSection title={t("Content")} icon={PenLine}>
        <div className="grid gap-1.5">
          <Label htmlFor="article-body">{t("Body")}</Label>
          <MarkdownEditor id="article-body" label={t("Body")} value={body} maxLength={articleLimits.body} onChange={setBody} {...invalidProps("article-body", shown.body, "article-body-hint")} />
          <p id="article-body-hint" className="text-xs text-muted-foreground">
            {t("Formatted with Markdown. Use the buttons, or Ctrl+B, Ctrl+I, Ctrl+E and Ctrl+K for bold, italic, code and links. HTML shows as text; images aren't shown.")}
          </p>
          <FieldError id="article-body" message={shown.body} />
        </div>
      </FormSection>
      <FormSection title={t("Audience")} icon={Users}>
        <label className="flex items-center gap-2 text-sm">
          <input type="radio" name="audience" checked={audience === "Internal"} onChange={() => setAudience("Internal")} />
          {t("Staff only")}
        </label>
        <label className="flex items-center gap-2 text-sm">
          <input type="radio" name="audience" checked={audience === "Public"} onChange={() => setAudience("Public")} />
          {t("Everyone, including the self-service portal (once published)")}
        </label>
      </FormSection>
      <FormActions>
        <Button type="submit" disabled={submitting}>
          {submitting ? t("Saving…") : t("Save")}
        </Button>
      </FormActions>
    </form>
  );
}
