import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { expect, it, vi } from "vitest";
import type { Impact } from "@/api/queries";
import { CiImpactPage } from "@/routes/ImpactPage";
import { renderWithRouter } from "@/test/renderWithRouter";
import { layOut, reasonsFor } from "./impactModel";

const item = (id: string, step: number, status = "Active") => ({ id, name: id, typeKey: "server", status, step }) as Impact["items"][number];
const link = (sourceId: string, kind: string, targetId: string) => ({ sourceId, kind, targetId }) as Impact["links"][number];
const map: Impact = {
  items: [item("rack", 0), item("web", 1), item("db", 1, "Inactive"), item("app", 2)],
  links: [link("rack", "Contains", "web"), link("rack", "Contains", "db"), link("app", "RunsOn", "web"), link("web", "Uses", "db")],
  isTruncated: false,
};
const { useItemImpact } = vi.hoisted(() => ({ useItemImpact: vi.fn() }));

vi.mock("@/api/queries", () => ({
  useItemImpact,
  useWorkItemImpact: vi.fn(),
  useWorkItem: vi.fn(),
  useConfigurationItem: () => ({ data: { item: { id: "rack", name: "rack" } } }),
  useTypes: () => ({ data: [{ key: "server", name: "Server" }] }),
}));

it("puts each step in its own column without overlaps", () => {
  const { items, links, width } = layOut(map);
  const at = (id: string) => items.find((i) => i.item.id === id) ?? { x: NaN, y: NaN };
  expect(at("rack").x).toBeLessThan(at("web").x);
  expect(at("web").x).toBe(at("db").x);
  expect(at("web").y).not.toBe(at("db").y);
  expect(links).toHaveLength(4);
  // Lines run away from the start, whichever side the relationship was recorded on.
  expect(links.find((l) => l.to === "app")?.from).toBe("web");
  expect(width).toBeGreaterThan(at("app").x);
});

it("says why an item is affected", () => {
  expect(map.items.map((i) => reasonsFor(map, i))).toEqual([[], ["is part of rack"], ["is part of rack"], ["runs on web"]]);
});

it("shows the map, the same as a list, and the other direction", async () => {
  useItemImpact.mockReturnValue({ isPending: false, isError: false, data: map });
  await renderWithRouter(<CiImpactPage id="rack" />);
  const drawn = within(await screen.findByRole("group", { name: "Impact map" }));
  expect(drawn.getAllByRole("link")).toHaveLength(4);
  expect(screen.getByRole("status")).toHaveTextContent("3 other items.");
  await userEvent.click(screen.getByRole("button", { name: "Show list" }));
  expect(within(screen.getByRole("row", { name: /^app/ })).getByText("runs on web")).toBeVisible();
  await userEvent.selectOptions(screen.getByLabelText("Show"), "What it needs to work");
  expect(useItemImpact).toHaveBeenLastCalledWith("rack", "Needs");
});

it("says when nothing depends on it", async () => {
  useItemImpact.mockReturnValue({ isPending: false, isError: false, data: { items: [item("rack", 0)], links: [], isTruncated: false } });
  await renderWithRouter(<CiImpactPage id="rack" />);
  expect(await screen.findByText(/No other items are recorded as depending on it/)).toBeVisible();
});
