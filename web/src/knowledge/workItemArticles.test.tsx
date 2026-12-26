import { fireEvent, screen } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { ArticleSummary } from "@/api/queries";
import { renderWithRouter } from "@/test/renderWithRouter";
import { WorkItemArticles } from "./WorkItemArticles";

const mutate = vi.fn();
let linked: ArticleSummary[] = [];
let found: ArticleSummary[] = [];

vi.mock("@/api/queries", () => ({
  useWorkItemArticles: () => ({ isPending: false, isError: false, data: linked }),
  useLinkArticle: () => ({ mutate, isPending: false, isError: false, error: null }),
  useArticles: (q: string, _status: unknown, options?: { enabled?: boolean }) =>
    options?.enabled === false ? { isPending: true, isError: false, data: undefined } : { isPending: false, isError: false, data: { pages: [{ items: found.filter((a) => a.title.includes(q)) }] } },
}));

const article = (id: string, title: string, overrides: Partial<ArticleSummary> = {}): ArticleSummary => ({
  id,
  number: `KB00000${id}`,
  title,
  summary: null,
  audience: "Public",
  status: "Published",
  updatedAt: "2026-12-26T00:00:00Z",
  publishedAt: "2026-12-26T00:00:00Z",
  category: null,
  ...overrides,
});

beforeEach(() => {
  mutate.mockReset();
  linked = [];
  found = [];
});

describe("WorkItemArticles", () => {
  it("lists linked articles and lets editors remove them", async () => {
    linked = [article("1", "Fix printer jams"), article("2", "Firmware notes", { status: "Draft", audience: "Internal" })];
    renderWithRouter(<WorkItemArticles workItemId="w-1" canEdit />);
    expect(await screen.findByRole("link", { name: "Fix printer jams" })).toHaveAttribute("href", "/knowledge/1");
    expect(screen.getByText(/KB000002, Draft/)).toBeInTheDocument();

    fireEvent.click(screen.getAllByRole("button", { name: "Remove" })[0] as HTMLElement);
    expect(mutate).toHaveBeenCalledWith({ articleId: "1", link: false });
  });

  it("finds articles to link, leaving out retired and already linked ones", async () => {
    linked = [article("1", "Printer jams")];
    found = [article("1", "Printer jams"), article("3", "Printer drivers"), article("4", "Printer setup (old)", { status: "Retired" })];
    renderWithRouter(<WorkItemArticles workItemId="w-1" canEdit />);
    fireEvent.click(await screen.findByRole("button", { name: "Add" }));
    fireEvent.change(screen.getByLabelText("Find an article"), { target: { value: "Printer" } });
    fireEvent.submit(screen.getByLabelText("Find an article").closest("form") as HTMLFormElement);

    const select = await screen.findAllByRole("button", { name: "Select" });
    expect(select).toHaveLength(1);
    expect(screen.getByText("Printer drivers")).toBeInTheDocument();
    fireEvent.click(select[0] as HTMLElement);
    expect(mutate).toHaveBeenCalledWith({ articleId: "3", link: true }, expect.anything());
  });

  it("shows requesters a read-only list in the portal, and nothing when none are linked", async () => {
    const { unmount } = renderWithRouter(<WorkItemArticles workItemId="w-1" canEdit portal />);
    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(screen.queryByText("Articles that may help")).toBeNull();
    unmount();

    linked = [article("1", "Fix printer jams")];
    renderWithRouter(<WorkItemArticles workItemId="w-1" canEdit portal />);
    expect(await screen.findByRole("link", { name: "Fix printer jams" })).toHaveAttribute("href", "/portal/articles/1");
    expect(screen.queryByRole("button", { name: "Add" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Remove" })).toBeNull();
  });
});
