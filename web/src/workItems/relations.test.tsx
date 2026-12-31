import { fireEvent, screen } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "@/api/client";
import { renderWithRouter } from "@/test/renderWithRouter";
import { kindsFrom, relationPhrase } from "./relationModel";
import { WorkItemRelations } from "./WorkItemRelations";

const mutate = vi.fn();
const searched: (string | undefined)[] = [];
const other = (id: string, number: string) => ({
  id, number, typeKey: "problem", coreTypeKey: "problem", title: `<b>${number}</b>`, status: "new", statusLabel: "New", stateCategory: "New", priority: 3,
});

vi.mock("@/api/queries", () => ({
  useWorkItemRelations: () => ({
    isPending: false,
    isError: false,
    data: [{ id: "r-1", kind: "CausedBy", direction: "Outgoing", other: { ...other("p-1", "PRB000001"), workaround: "Reconnect.", knownError: true }, createdAt: "2026-12-01T00:00:00Z" }],
  }),
  useChangeWorkItemRelation: () => ({ mutate, isPending: false, isError: false, error: null }),
  useWorkItems: (filter: string | undefined, q: string) => {
    searched.push(filter);
    if (q === "status:printer") return { isPending: false, isError: true, error: new ApiError(400, { title: "Invalid.", errors: { q: ["'status' has no value 'printer'."] } }), refetch: vi.fn() };
    return { isPending: false, isError: false, data: q ? { pages: [{ items: [other("p-1", "PRB000001"), other("p-2", "PRB000002")] }] } : undefined };
  },
}));

describe("relation wording", () => {
  it("reads each kind from both ends and shows unknown kinds by name", () => {
    expect(relationPhrase({ kind: "CausedBy", direction: "Outgoing" })).toBe("Caused by");
    expect(relationPhrase({ kind: "CausedBy", direction: "Incoming" })).toBe("Causes");
    expect(relationPhrase({ kind: "FixedBy", direction: "Incoming" })).toBe("Fixes");
    expect(relationPhrase({ kind: "Blocks" as never, direction: "Outgoing" })).toBe("Blocks");
  });

  it("offers only the kinds the item's type can start", () => {
    expect(kindsFrom("incident").map((k) => k.kind)).toEqual(["CausedBy", "FixedBy", "DuplicateOf", "RelatedTo"]);
    expect(kindsFrom("problem").map((k) => k.kind)).toEqual(["FixedBy", "DuplicateOf", "RelatedTo"]);
    expect(kindsFrom("service_request").map((k) => k.kind)).toEqual(["DuplicateOf", "RelatedTo"]);
  });
});

describe("WorkItemRelations", () => {
  beforeEach(() => {
    mutate.mockReset();
    searched.length = 0;
  });

  it("says why a search can't be read", async () => {
    renderWithRouter(<WorkItemRelations workItemId="i-1" coreTypeKey="incident" canEdit />);
    fireEvent.click(await screen.findByRole("button", { name: "Add" }));
    fireEvent.change(screen.getByLabelText("Find a work item"), { target: { value: "status:printer" } });
    fireEvent.submit(screen.getByRole("search"));
    expect(await screen.findByText("'status' has no value 'printer'.")).toBeInTheDocument();
  });

  it("lists relations as text and adds one to a problem found by search", async () => {
    renderWithRouter(<WorkItemRelations workItemId="i-1" coreTypeKey="incident" canEdit />);
    const link = await screen.findByRole("link", { name: "PRB000001" });
    expect(link).toHaveAttribute("href", "/work-items/p-1");
    expect(screen.getByText("Caused by")).toBeInTheDocument();
    expect(document.querySelector("b")).toBeNull();
    expect(screen.getByText("Known error")).toBeInTheDocument();
    expect(screen.getByText("Reconnect.")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Add" }));
    fireEvent.change(screen.getByLabelText("Find a work item"), { target: { value: "VPN" } });
    fireEvent.submit(screen.getByRole("search"));

    // Searches only problems, and leaves out ones already linked.
    expect(searched.at(-1)).toBe(JSON.stringify({ "==": [{ var: "coreTypeKey" }, "problem"] }));
    const select = await screen.findAllByRole("button", { name: "Select" });
    expect(select).toHaveLength(1);
    fireEvent.click(select[0]);
    expect(mutate).toHaveBeenCalledWith({ kind: "CausedBy", targetId: "p-2" }, expect.anything());
  });

  it("removes relations, and hides changes from people who can't edit", async () => {
    const { unmount } = renderWithRouter(<WorkItemRelations workItemId="i-1" coreTypeKey="incident" canEdit />);
    fireEvent.click(await screen.findByRole("button", { name: "Remove" }));
    expect(mutate).toHaveBeenCalledWith({ relationId: "r-1" });
    unmount();

    renderWithRouter(<WorkItemRelations workItemId="i-1" coreTypeKey="incident" canEdit={false} />);
    await screen.findByRole("link", { name: "PRB000001" });
    expect(screen.queryByRole("button", { name: "Add" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Remove" })).toBeNull();
  });
});
