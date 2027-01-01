import { fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import type { Article, ArticleSummary } from "@/api/queries";
import { renderWithRouter } from "@/test/renderWithRouter";
import { ArticleForm } from "./ArticleForm";
import { ArticleList } from "./ArticleList";
import { ArticleView } from "./ArticleView";
import { renderMarkdown } from "@/markdown/renderMarkdown";
import { audienceLabel, canChangeRevision, canEdit, canPublishArticles, canWriteArticles, statusLabel, validateArticle } from "./knowledgeModel";

const me = (...permissions: string[]) => ({ permissions: permissions.map((permission) => ({ permission })) });

const article: Article = {
  id: "0190f0a0-0000-7000-8000-000000000001",
  number: "KB000007",
  title: "<img src=x onerror=alert(1)>",
  summary: "Short",
  body: "Line one\n<script>alert(1)</script>\nLine three",
  audience: "Public",
  status: "Draft",
  author: { id: "p", displayName: "Pat" },
  createdAt: "2026-12-01T10:00:00Z",
  updatedAt: "2026-12-01T11:00:00Z",
  publishedAt: null,
  retiredAt: null,
  openRevisionId: null,
  category: null,
};

describe("knowledge permissions", () => {
  it("lets writers edit drafts and only publishers change published articles", () => {
    expect(canWriteArticles(me("kb.read"))).toBe(false);
    expect(canWriteArticles(me("kb.draft"))).toBe(true);
    expect(canPublishArticles(me("kb.draft"))).toBe(false);
    const mine = { id: "me", displayName: "Me" };
    const theirs = { id: "them", displayName: "Them" };
    expect(canEdit({ status: "Draft", author: mine }, me("kb.draft"), "me")).toBe(true);
    expect(canEdit({ status: "Draft", author: theirs }, me("kb.draft"), "me")).toBe(false);
    expect(canEdit({ status: "Draft", author: theirs }, me("kb.draft", "kb.publish"), "me")).toBe(true);
    expect(canEdit({ status: "Published", author: mine }, me("kb.draft"), "me")).toBe(false);
    expect(canEdit({ status: "Retired", author: theirs }, me("kb.draft", "kb.publish"), "me")).toBe(true);
    expect(canEdit({ status: "Draft", author: mine }, me("kb.draft"), undefined)).toBe(false);
    expect(canEdit({ status: "Draft", author: mine }, undefined, "me")).toBe(false);
    expect(canEdit({ status: "InReview", author: mine }, me("kb.draft"), "me")).toBe(false);
    expect(canEdit({ status: "InReview", author: theirs }, me("kb.draft", "kb.publish"), "me")).toBe(true);
    expect(canEdit({ status: "Published", author: mine }, me("kb.draft", "kb.publish"), "me")).toBe(false);
  });

  it("lets the author change a draft revision and a publisher change any open one", () => {
    const mine = { id: "me", displayName: "Me" };
    const theirs = { id: "them", displayName: "Them" };
    expect(canChangeRevision({ status: "Draft", author: mine }, me("kb.draft"), "me")).toBe(true);
    expect(canChangeRevision({ status: "Draft", author: theirs }, me("kb.draft"), "me")).toBe(false);
    expect(canChangeRevision({ status: "InReview", author: mine }, me("kb.draft"), "me")).toBe(false);
    expect(canChangeRevision({ status: "InReview", author: theirs }, me("kb.draft", "kb.publish"), "me")).toBe(true);
    expect(canChangeRevision({ status: "Published", author: mine }, me("kb.draft", "kb.publish"), "me")).toBe(false);
  });

  it("labels unknown states as they are and unknown audiences as restricted", () => {
    expect(statusLabel("InReview")).toBe("In review");
    expect(statusLabel("Archived")).toBe("Archived");
    expect(audienceLabel("Public")).toBe("Everyone (portal)");
    expect(audienceLabel("Partners")).toBe("Staff only");
  });
});

describe("validateArticle", () => {
  it("requires a title and body and checks lengths", () => {
    expect(validateArticle({ title: " ", summary: null, body: "", audience: null })).toEqual({ title: "A title is required.", body: "A body is required." });
    expect(validateArticle({ title: "x".repeat(201), summary: "s".repeat(501), body: "ok", audience: null })).toHaveProperty("summary");
    expect(validateArticle({ title: "Ok", summary: null, body: "Fine", audience: "Internal" })).toEqual({});
  });
});

describe("ArticleView", () => {
  it("formats Markdown but shows typed HTML as text", () => {
    render(<ArticleView article={article} />);
    expect(screen.getByRole("heading", { name: "<img src=x onerror=alert(1)>" })).toBeInTheDocument();
    expect(document.querySelector("img, script")).toBeNull();
    expect(screen.getByText(/<script>alert\(1\)<\/script>/)).toBeInTheDocument();
  });

  it("prints, saying so on paper when it isn't published", () => {
    const print = vi.spyOn(window, "print").mockImplementation(() => undefined);
    const { rerender } = render(<ArticleView article={article} />);
    fireEvent.click(screen.getByRole("button", { name: "Print" }));
    expect(print).toHaveBeenCalledOnce();
    expect(screen.getByText(/· Draft/)).toHaveClass("hidden", "print:inline");
    rerender(<ArticleView article={{ ...article, status: "Published" }} />);
    expect(screen.queryByText(/· Draft/)).not.toBeInTheDocument();
    print.mockRestore();
  });
});

describe("renderMarkdown", () => {
  const dom = (markdown: string) => {
    const div = document.createElement("div");
    div.innerHTML = renderMarkdown(markdown);
    return div;
  };

  it("renders headings, lists, emphasis, code, tables and line breaks", () => {
    const html = dom("## Steps\n\n1. Open **Settings**\n2. Run `reset`\n\n| a | b |\n|---|---|\n| 1 | 2 |\n\nline one\nline two");
    expect(html.querySelector("h2")?.textContent).toBe("Steps");
    expect(html.querySelectorAll("ol li")).toHaveLength(2);
    expect(html.querySelector("strong")?.textContent).toBe("Settings");
    expect(html.querySelector("code")?.textContent).toBe("reset");
    expect(html.querySelector("td")?.textContent).toBe("1");
    expect(html.querySelector("br")).not.toBeNull();
  });

  it("keeps links to the web and mail, opening them safely", () => {
    const link = dom("[help](https://example.test/help) [mail](mailto:help@example.test)").querySelectorAll("a");
    expect(link[0]).toHaveAttribute("href", "https://example.test/help");
    expect(link[0]).toHaveAttribute("target", "_blank");
    expect(link[0]).toHaveAttribute("rel", "noopener noreferrer nofollow");
    expect(link[1]).toHaveAttribute("href", "mailto:help@example.test");
  });

  it.each([
    "<script>alert(1)</script>",
    "<img src=x onerror=alert(1)>",
    "![pixel](https://tracker.example.test/p.gif)",
    "[click](javascript:alert(1))",
    "[click](data:text/html,<script>alert(1)</script>)",
    "<a href=\"javascript:alert(1)\">x</a>",
    "<iframe src=https://example.test></iframe>",
    "<div style=\"position:fixed\" onclick=\"alert(1)\">x</div>",
    "<form action=https://evil.test><input name=password></form>",
  ])("never produces active content from %s", (markdown) => {
    const html = dom(markdown);
    expect(html.querySelector("script, img, iframe, form, input, style, [onerror], [onclick], [style]")).toBeNull();
    for (const a of html.querySelectorAll("a")) expect(a.getAttribute("href") ?? "").toMatch(/^(https?:|mailto:|$)/);
  });
});

describe("ArticleList", () => {
  const summary = { ...article, title: "Reset a password" } as ArticleSummary;

  it("links to the console page, or to the portal page in the portal", async () => {
    const { unmount } = renderWithRouter(<ArticleList articles={[summary]} showState />);
    expect(await screen.findByRole("link", { name: "Reset a password" })).toHaveAttribute("href", `/knowledge/${article.id}`);
    expect(screen.getByText(/KB000007 · Everyone/)).toBeInTheDocument();
    expect(screen.getByText("Draft")).toHaveAttribute("data-tone", "neutral");
    unmount();

    renderWithRouter(<ArticleList articles={[summary]} portal />);
    expect(await screen.findByRole("link", { name: "Reset a password" })).toHaveAttribute("href", `/portal/articles/${article.id}`);
    expect(screen.queryByText(/KB000007/)).toBeNull();
  });
});

describe("ArticleForm", () => {
  it("starts new articles as staff only and submits what was typed", () => {
    const onSubmit = vi.fn();
    render(<ArticleForm categories={[{ key: "network", label: "Network" }]} submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    expect(screen.getByRole("radio", { name: "Staff only" })).toBeChecked();

    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(onSubmit).not.toHaveBeenCalled();
    expect(screen.getByText("A title is required.")).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText("Title"), { target: { value: "VPN" } });
    fireEvent.change(screen.getByLabelText("Body"), { target: { value: "Steps" } });
    fireEvent.click(screen.getByRole("radio", { name: /Everyone/ }));
    fireEvent.change(screen.getByLabelText("Category"), { target: { value: "network" } });
    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(onSubmit).toHaveBeenCalledWith({ title: "VPN", summary: null, body: "Steps", audience: "Public", category: "network" });
  });

  it("shows server errors by field", () => {
    render(<ArticleForm initial={{ ...article, category: "retired_topic" }} submitting={false} serverErrors={{ body: "Too long." }} onSubmit={vi.fn()} />);
    expect(screen.getByText("Too long.")).toBeInTheDocument();
    // A category no longer offered stays selected rather than being dropped.
    expect(screen.getByLabelText("Category")).toHaveValue("retired_topic");
    expect(screen.getByRole("radio", { name: /Everyone/ })).toBeChecked();
  });
});
