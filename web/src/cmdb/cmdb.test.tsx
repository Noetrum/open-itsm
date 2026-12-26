import { fireEvent, render, screen } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { renderWithRouter } from "@/test/renderWithRouter";
import { CiForm } from "./CiForm";
import { canManageCmdb, canReadCmdb, relationshipKinds, relationshipPhrase } from "./cmdbModel";
import { WorkItemCis } from "./WorkItemCis";

const mutate = vi.fn();
const linked = [{ id: "ci-1", typeKey: "server", name: "<b>web-01</b>", status: "Retired", updatedAt: "2026-12-01T00:00:00Z" }];

vi.mock("@/api/queries", () => ({
  useWorkItemConfigurationItems: () => ({ isPending: false, isError: false, data: linked }),
  useLinkConfigurationItem: () => ({ mutate, isPending: false, isError: false, error: null }),
  useConfigurationItems: () => ({ isPending: false, isError: false, data: { pages: [{ items: [] }] } }),
}));

const me = (...permissions: string[]) => ({ permissions: permissions.map((permission) => ({ permission })) });

describe("cmdb permissions and wording", () => {
  it("reads and manages only with the matching permission", () => {
    expect(canReadCmdb(me("cmdb.read"))).toBe(true);
    expect(canManageCmdb(me("cmdb.read"))).toBe(false);
    expect(canManageCmdb(me("cmdb.manage"))).toBe(true);
    expect(canReadCmdb(undefined)).toBe(false);
  });

  it("phrases every kind from both ends and shows unknown kinds as they are", () => {
    expect(relationshipPhrase("RunsOn", "Outgoing")).toBe("runs on");
    expect(relationshipPhrase("RunsOn", "Incoming")).toBe("runs");
    expect(relationshipPhrase("HostedOn", "Incoming")).toBe("hosts");
    for (const kind of relationshipKinds) {
      expect(relationshipPhrase(kind, "Outgoing")).not.toBe(kind);
      expect(relationshipPhrase(kind, "Incoming")).not.toMatch(/incoming/);
    }
    expect(relationshipPhrase("Mirrors", "Outgoing")).toBe("Mirrors");
    expect(relationshipPhrase("Mirrors", "Incoming")).toBe("(Mirrors, incoming)");
  });
});

describe("WorkItemCis", () => {
  beforeEach(() => mutate.mockReset());

  it("lists linked items as text and lets editors remove them", async () => {
    renderWithRouter(<WorkItemCis workItemId="w-1" canEdit />);
    const link = await screen.findByRole("link", { name: "<b>web-01</b>" });
    expect(link).toHaveAttribute("href", "/cmdb/ci-1");
    expect(document.querySelector("b")).toBeNull();
    expect(screen.getByText(/server, Retired/)).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Remove" }));
    expect(mutate).toHaveBeenCalledWith({ itemId: "ci-1", link: false });
  });

  it("hides changes from people who can't edit the work item", async () => {
    renderWithRouter(<WorkItemCis workItemId="w-1" canEdit={false} />);
    await screen.findByRole("link", { name: "<b>web-01</b>" });
    expect(screen.queryByRole("button", { name: "Remove" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Add" })).toBeNull();
  });
});

describe("CiForm", () => {
  it("requires a name and submits the chosen type", () => {
    const onSubmit = vi.fn();
    render(<CiForm types={[{ key: "server", name: "Server" }, { key: "application", name: "Application" }]} submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(onSubmit).not.toHaveBeenCalled();
    expect(screen.getByText("A name is required.")).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText("Type"), { target: { value: "application" } });
    fireEvent.change(screen.getByLabelText("Name"), { target: { value: " Billing " } });
    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(onSubmit).toHaveBeenCalledWith({ typeKey: "application", name: "Billing", description: null, status: "Active" });
  });

  it("shows extension field errors from the server", () => {
    render(<CiForm types={[{ key: "server", name: "Server" }]} submitting={false} serverErrors={{ "ext.rack": "Required." }} onSubmit={vi.fn()} />);
    expect(screen.getByText("ext.rack: Required.")).toBeInTheDocument();
  });
});
