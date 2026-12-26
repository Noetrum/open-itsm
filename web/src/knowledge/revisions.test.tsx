import { fireEvent, render, screen } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { Article, ArticleRevision } from "@/api/queries";
import { RevisionHistory, RevisionPanel } from "./RevisionPanel";

const mutate = vi.fn();
let revision: ArticleRevision;

vi.mock("@/api/queries", () => ({
  useArticleRevision: (_articleId: string, revisionId: string | null) =>
    revisionId === null ? { isPending: true, isError: false } : { isPending: false, isError: false, data: { revision, etag: 'W/"7"' } },
  useArticleRevisions: () => ({
    data: [
      { ...revision, id: "r-2", number: 2, status: "Draft", title: "Unpublished" },
      { ...revision, id: "r-1", number: 1, status: "Published", title: "First text", publishedAt: "2026-12-01T10:00:00Z" },
    ],
  }),
  useChangeRevision: () => ({ mutate, isPending: false, error: null }),
  useKnowledgeCategories: () => ({ active: [], labels: new Map() }),
}));

const me = (...permissions: string[]) => ({ permissions: permissions.map((permission) => ({ permission })) });

const article: Article = {
  id: "a-1",
  number: "KB000001",
  title: "Live title",
  summary: null,
  body: "Live body",
  audience: "Internal",
  status: "Published",
  author: { id: "p", displayName: "Pat" },
  createdAt: "2026-12-01T10:00:00Z",
  updatedAt: "2026-12-01T11:00:00Z",
  publishedAt: "2026-12-01T11:00:00Z",
  retiredAt: null,
  openRevisionId: null,
  category: null,
};

beforeEach(() => {
  mutate.mockReset();
  revision = {
    id: "r-2",
    articleId: "a-1",
    number: 2,
    title: "Proposed title",
    summary: null,
    body: "Proposed <script>alert(1)</script> **body**",
    audience: "Internal",
    status: "Draft",
    author: { id: "me", displayName: "Me" },
    createdAt: "2026-12-02T10:00:00Z",
    updatedAt: "2026-12-02T10:00:00Z",
    publishedAt: null,
    category: null,
  };
});

describe("RevisionPanel", () => {
  it("offers to propose changes to a published article with none open", () => {
    render(<RevisionPanel article={article} me={me("kb.draft")} myPersonId="me" />);
    fireEvent.click(screen.getByRole("button", { name: "Propose changes" }));
    expect(mutate).toHaveBeenCalledWith({ action: "start" });
  });

  it("shows nothing for articles that are not published", () => {
    const { container } = render(<RevisionPanel article={{ ...article, status: "Draft" }} me={me("kb.draft")} myPersonId="me" />);
    expect(container).toBeEmptyDOMElement();
  });

  it("lets the author edit, submit and discard their draft changes, but not publish them", () => {
    render(<RevisionPanel article={{ ...article, openRevisionId: "r-2" }} me={me("kb.draft")} myPersonId="me" />);
    expect(screen.getByText("Proposed title")).toBeInTheDocument();
    expect(document.querySelector("script")).toBeNull();
    expect(screen.queryByRole("button", { name: "Publish changes" })).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Submit for review" }));
    expect(mutate).toHaveBeenCalledWith({ action: "submit", revisionId: "r-2", etag: 'W/"7"' });
    fireEvent.click(screen.getByRole("button", { name: "Edit changes" }));
    expect(screen.getByDisplayValue("Proposed title")).toBeInTheDocument();
  });

  it("leaves someone else's changes read-only for writers", () => {
    render(<RevisionPanel article={{ ...article, openRevisionId: "r-2" }} me={me("kb.draft")} myPersonId="other" />);
    expect(screen.queryByRole("button", { name: "Edit changes" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Discard" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Submit for review" })).toBeNull();
  });

  it("lets a publisher return or publish changes in review", () => {
    revision = { ...revision, status: "InReview", author: { id: "them", displayName: "Them" } };
    render(<RevisionPanel article={{ ...article, openRevisionId: "r-2" }} me={me("kb.draft", "kb.publish")} myPersonId="me" />);
    expect(screen.getByText(/In review/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Return to draft" }));
    expect(mutate).toHaveBeenCalledWith({ action: "return", revisionId: "r-2", etag: 'W/"7"' });
    fireEvent.click(screen.getByRole("button", { name: "Publish changes" }));
    expect(mutate).toHaveBeenCalledWith({ action: "publish", revisionId: "r-2", etag: 'W/"7"' });
  });
});

describe("RevisionHistory", () => {
  it("lists only published revisions", () => {
    render(<RevisionHistory articleId="a-1" />);
    expect(screen.getByText("History (1)")).toBeInTheDocument();
    expect(screen.getByText(/Revision 1: First text/)).toBeInTheDocument();
    expect(screen.queryByText(/Unpublished/)).toBeNull();
  });
});
