import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { Schemas } from "@/api/client";
import { renderWithRouter } from "@/test/renderWithRouter";
import { creatableTypes } from "./creatableTypes";
import { NewWorkItemMenu } from "./NewWorkItemMenu";

const type = (key: string, name: string, parentKey: string | null = "work_item", extra: Partial<Schemas["TypeSummaryDto"]> = {}): Schemas["TypeSummaryDto"] => ({
  key,
  name,
  parentKey,
  family: "WorkItem",
  isAbstract: false,
  isCore: true,
  description: null,
  ...extra,
});

const types = [
  type("work_item", "Work Item", null, { isAbstract: true }),
  type("task", "Task"),
  type("change", "Change"),
  type("firewall_change", "Firewall change", "change", { isCore: false }),
  type("audit_finding", "Audit finding", "work_item", { isCore: false }),
  type("incident", "Incident"),
  type("server", "Server", null, { family: "ConfigurationItem" }),
];

const state = vi.hoisted(() => ({ permissions: [] as { permission: string }[] }));
vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: state.permissions } }),
  useTypes: () => ({ isError: false, isPending: false, data: types }),
}));

it("offers core types in a familiar order, each with the types derived from it", () => {
  expect(creatableTypes(types).map((t) => t.key)).toEqual(["incident", "change", "firewall_change", "task", "audit_finding"]);
});

describe("NewWorkItemMenu", () => {
  beforeEach(() => {
    state.permissions = [{ permission: "workitems.create" }];
  });

  it("links to the form for each type, and closes with Escape or a click elsewhere", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<NewWorkItemMenu />);
    const button = await screen.findByRole("button", { name: "New" });
    expect(screen.queryByRole("link")).not.toBeInTheDocument();

    await user.click(button);
    expect(screen.getByRole("link", { name: "Change" })).toHaveAttribute("href", "/work-items/new?type=change");
    await user.keyboard("{Escape}");
    expect(screen.queryByRole("link")).not.toBeInTheDocument();
    expect(button).toHaveFocus();

    await user.click(button);
    await user.click(document.body);
    expect(button).toHaveAttribute("aria-expanded", "false");
  });

  it("is hidden from people who can't create work items", async () => {
    state.permissions = [{ permission: "workitems.read" }];
    await renderWithRouter(<NewWorkItemMenu />);
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
  });
});
