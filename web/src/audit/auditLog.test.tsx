import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { AuditEntry, AuditFilter } from "@/api/queries";
import { emptyForm, entityRoute, formatValue, toFilter } from "@/audit/auditModel";
import { AuditLogPage } from "@/routes/AuditLogPage";
import { renderWithRouter } from "@/test/renderWithRouter";

const state = vi.hoisted(() => ({ filters: [] as unknown[], entries: [] as unknown[] }));

vi.mock("@/api/queries", () => ({
  useAuditLog: (filter: AuditFilter) => {
    state.filters.push(filter);
    return { isPending: false, isError: false, data: { pages: [{ items: state.entries, nextBefore: null }] }, hasNextPage: false };
  },
}));

const update: AuditEntry = {
  id: "e1",
  occurredAt: "2026-12-26T12:00:00Z",
  actorId: "p-1",
  actorKind: "User",
  action: "Updated",
  entityType: "servicedesk.work_item",
  entityId: "w-1",
  changes: [{ path: "priority", old: 3, new: 1, ruleKey: null }],
  traceId: null,
  via: "email",
  viaReference: null,
};

describe("audit model", () => {
  it("builds filters from the form and checks them", () => {
    expect(toFilter(emptyForm)).toEqual({ filter: {} });
    expect(toFilter({ ...emptyForm, entityId: "w-1" })).toEqual({ error: "Choose an entity type to filter by entity id." });
    const from = new Date(2026, 11, 26, 9, 0).toISOString();
    expect(toFilter({ ...emptyForm, entityType: " cmdb.item ", from: "2026-12-26T09:00" })).toEqual({ filter: { entityType: "cmdb.item", from } });
    expect(toFilter({ ...emptyForm, from: "2026-12-26T09:00", to: "2026-12-26T09:00" })).toEqual({ error: "The end must be later than the start." });
  });

  it("formats values and links records that have pages", () => {
    expect(formatValue(null)).toBe("(none)");
    expect(formatValue("Open")).toBe("Open");
    expect(formatValue({ a: 1 })).toBe('{"a":1}');
    expect(formatValue("x".repeat(250))).toHaveLength(201);
    expect(entityRoute(update)).toBe("/work-items/$id");
    expect(entityRoute({ ...update, action: "Deleted" })).toBeUndefined();
    expect(entityRoute({ ...update, entityType: "access.role" })).toBeUndefined();
  });
});

describe("AuditLogPage", () => {
  beforeEach(() => {
    state.filters = [];
    state.entries = [update];
  });

  it("shows entries with their changes and searches with the form", async () => {
    await renderWithRouter(<AuditLogPage />);
    expect(await screen.findByText("priority")).toBeInTheDocument();
    expect(screen.getByText("via email")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /servicedesk\.work_item/ })).toHaveAttribute("href", "/work-items/w-1");

    await userEvent.type(screen.getByLabelText("Entity type"), "cmdb.item");
    await userEvent.click(screen.getByRole("button", { name: "Search" }));
    expect(state.filters.at(-1)).toEqual({ entityType: "cmdb.item" });

    await userEvent.clear(screen.getByLabelText("Entity type"));
    await userEvent.type(screen.getByLabelText("Entity id"), "x");
    await userEvent.click(screen.getByRole("button", { name: "Search" }));
    expect(screen.getByRole("alert")).toHaveTextContent("Choose an entity type");
    expect(state.filters.at(-1)).toEqual({ entityType: "cmdb.item" });
  });
});
