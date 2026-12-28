import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { CmdbPage } from "@/routes/CmdbPage";
import { renderWithRouter } from "@/test/renderWithRouter";

const state = vi.hoisted(() => ({ calls: [] as (number | undefined)[], expiring: [] as (boolean | undefined)[] }));

vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: [{ permission: "cmdb.read" }] } }),
  useTypes: () => ({ data: [{ key: "server", name: "Server", family: "ConfigurationItem" }] }),
  useConfigurationItems: (_q: unknown, _type: unknown, _status: unknown, options?: { notSeenForDays?: number; expiring?: boolean }) => {
    state.expiring.push(options?.expiring);
    state.calls.push(options?.notSeenForDays);
    const items = [
      { id: "ci-1", typeKey: "server", name: "web-01", status: "Active", updatedAt: "2026-12-01T00:00:00Z", lastSeenAt: "2026-12-20T00:00:00Z" },
      { id: "ci-2", typeKey: "server", name: "hand-made", status: "Active", updatedAt: "2026-12-01T00:00:00Z", lastSeenAt: null },
    ];
    return { isPending: false, isError: false, data: { pages: [{ items }] }, hasNextPage: false };
  },
}));

describe("CmdbPage", () => {
  beforeEach(() => {
    state.calls.length = 0;
  });

  it("shows when synced items were last seen and filters to stale ones", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<CmdbPage />);

    const manual = await screen.findByRole("row", { name: /hand-made/ });
    expect(manual).toHaveTextContent("—");
    expect(screen.getByRole("row", { name: /web-01/ })).not.toHaveTextContent("—");
    expect(state.calls.at(-1)).toBeUndefined();

    await user.selectOptions(screen.getByLabelText("Last synced"), "Not seen for 30 days");
    expect(state.calls.at(-1)).toBe(30);
  });

  it("filters to items that expire soon, as reminders link to", async () => {
    const onExpiringChange = vi.fn();
    renderWithRouter(<CmdbPage expiring onExpiringChange={onExpiringChange} />);
    const filter = await screen.findByLabelText("Expiring soon");
    expect(filter).toBeChecked();
    expect(state.expiring.at(-1)).toBe(true);
    await userEvent.click(filter);
    expect(onExpiringChange).toHaveBeenCalledExactlyOnceWith(false);
  });
});
