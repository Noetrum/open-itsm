import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { HelpArticles } from "@/portal/HelpArticles";
import { renderWithRouter } from "@/test/renderWithRouter";

const state = vi.hoisted(() => ({
  calls: [] as { q: string | undefined; category: string | undefined }[],
  categories: [] as { key: string; label: string }[],
}));

const article = (n: number, category: string | null) => ({
  id: `0190f000-0000-7000-8000-00000000000${n}`,
  number: `KB00000${n}`,
  title: `Article ${n}`,
  summary: null,
  status: "Published",
  audience: "Public",
  category,
  updatedAt: "",
});

vi.mock("@/api/queries", () => ({
  useKnowledgeCategories: () => ({ active: state.categories, labels: new Map(state.categories.map((c) => [c.key, c.label])) }),
  useArticles: (q: string | undefined, _status: unknown, options?: { category?: string }) => {
    state.calls.push({ q, category: options?.category });
    const items = [1, 2, 3, 4, 5, 6, 7].map((n) => article(n, n % 2 ? "vpn" : null));
    return { isPending: false, isError: false, data: { pages: [{ items }] } };
  },
}));

describe("HelpArticles", () => {
  beforeEach(() => {
    state.calls.length = 0;
    state.categories = [{ key: "vpn", label: "VPN and remote access" }];
  });

  it("shows a few articles until narrowed, then all of a chosen category", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<HelpArticles />);
    expect(await screen.findAllByRole("link")).toHaveLength(5);
    expect(screen.getAllByText("VPN and remote access", { selector: "span" })).toHaveLength(3);

    await user.selectOptions(screen.getByLabelText("Category"), "vpn");
    expect(state.calls.at(-1)).toEqual({ q: undefined, category: "vpn" });
    expect(screen.getAllByRole("link")).toHaveLength(7);
    expect(screen.queryByText("VPN and remote access", { selector: "span" })).not.toBeInTheDocument();
  });

  it("hides the category filter when there are no categories", async () => {
    state.categories = [];
    await renderWithRouter(<HelpArticles />);
    await screen.findAllByRole("link");
    expect(screen.queryByLabelText("Category")).not.toBeInTheDocument();
  });
});
