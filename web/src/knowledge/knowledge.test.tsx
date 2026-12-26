import { fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import type { Article, ArticleSummary } from "@/api/queries";
import { renderWithRouter } from "@/test/renderWithRouter";
import { ArticleForm } from "./ArticleForm";
import { ArticleList } from "./ArticleList";
import { ArticleView } from "./ArticleView";
import { audienceLabel, canEdit, canPublishArticles, canWriteArticles, statusLabel, validateArticle } from "./knowledgeModel";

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
  });

  it("labels unknown states as they are and unknown audiences as restricted", () => {
    expect(statusLabel("InReview")).toBe("InReview");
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
  it("shows text, never HTML, keeping line breaks", () => {
    render(<ArticleView article={article} />);
    expect(screen.getByRole("heading", { name: "<img src=x onerror=alert(1)>" })).toBeInTheDocument();
    expect(document.querySelector("img, script")).toBeNull();
    expect(screen.getByText(/<script>alert\(1\)<\/script>/)).toHaveClass("whitespace-pre-wrap");
  });
});

describe("ArticleList", () => {
  const summary = { ...article, title: "Reset a password" } as ArticleSummary;

  it("links to the console page, or to the portal page in the portal", async () => {
    const { unmount } = renderWithRouter(<ArticleList articles={[summary]} showState />);
    expect(await screen.findByRole("link", { name: "Reset a password" })).toHaveAttribute("href", `/knowledge/${article.id}`);
    expect(screen.getByText(/KB000007 · Draft · Everyone/)).toBeInTheDocument();
    unmount();

    renderWithRouter(<ArticleList articles={[summary]} portal />);
    expect(await screen.findByRole("link", { name: "Reset a password" })).toHaveAttribute("href", `/portal/articles/${article.id}`);
    expect(screen.queryByText(/KB000007/)).toBeNull();
  });
});

describe("ArticleForm", () => {
  it("starts new articles as staff only and submits what was typed", () => {
    const onSubmit = vi.fn();
    render(<ArticleForm submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    expect(screen.getByRole("radio", { name: "Staff only" })).toBeChecked();

    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(onSubmit).not.toHaveBeenCalled();
    expect(screen.getByText("A title is required.")).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText("Title"), { target: { value: "VPN" } });
    fireEvent.change(screen.getByLabelText("Body"), { target: { value: "Steps" } });
    fireEvent.click(screen.getByRole("radio", { name: /Everyone/ }));
    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(onSubmit).toHaveBeenCalledWith({ title: "VPN", summary: null, body: "Steps", audience: "Public" });
  });

  it("shows server errors by field", () => {
    render(<ArticleForm initial={article} submitting={false} serverErrors={{ body: "Too long." }} onSubmit={vi.fn()} />);
    expect(screen.getByText("Too long.")).toBeInTheDocument();
    expect(screen.getByRole("radio", { name: /Everyone/ })).toBeChecked();
  });
});
