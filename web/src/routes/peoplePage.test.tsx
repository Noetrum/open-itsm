import { fireEvent, screen } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { renderWithRouter } from "@/test/renderWithRouter";
import { PersonPage } from "./PeoplePage";

const mutate = vi.fn();
let permissions: string[] = [];
let managerFromDirectory = false;

vi.mock("@/api/access", () => ({
  useSetManager: () => ({ mutate, isPending: false, error: null }),
  useRoleAssignments: () => ({
    isPending: false,
    isError: false,
    data: [
      { id: "a1", roleKey: "agent", roleName: "Agent", isPrivileged: false, person: { id: "p-1", name: "Uma User" }, group: null, expiresAt: null },
      { id: "a2", roleKey: "auditor", roleName: "Auditor", isPrivileged: false, person: null, group: { id: "g-1", name: "Night shift" }, expiresAt: null },
      { id: "a3", roleKey: "other", roleName: "Someone else's", isPrivileged: false, person: { id: "p-9", name: "Else" }, group: null, expiresAt: null },
      { id: "a4", roleKey: "other", roleName: "Another group's", isPrivileged: false, person: null, group: { id: "g-9", name: "Else" }, expiresAt: null },
    ],
  }),
}));
vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: permissions.map((permission) => ({ permission, scopes: ["All"] })) } }),
  usePeopleSearch: () => ({ data: [{ id: "p-3", displayName: "Morgan Manager", isActive: true }], isPending: false, isError: false }),
  usePerson: () => ({ isPending: false, isError: false, data: { id: "p-1", displayName: "Uma User", email: null, kind: "Person", isActive: true, groups: [{ id: "g-1", name: "Night shift" }], manager: { id: "p-2", displayName: "Lee Lead" }, managerFromDirectory } }),
}));

describe("PersonPage", () => {
  beforeEach(() => {
    mutate.mockReset();
    managerFromDirectory = false;
  });

  it("says when the manager comes from the directory", async () => {
    permissions = ["people.manage"];
    const { unmount } = renderWithRouter(<PersonPage id="p-1" />);
    await screen.findByRole("button", { name: "Save manager" });
    expect(screen.queryByText(/directory sync/)).toBeNull();
    unmount();

    managerFromDirectory = true;
    renderWithRouter(<PersonPage id="p-1" />);
    expect(await screen.findByText(/Set by the directory sync/)).toBeInTheDocument();
  });

  it("shows the person's own roles and their groups', to those who may see them", async () => {
    permissions = ["people.read", "roles.read"];
    const { unmount } = renderWithRouter(<PersonPage id="p-1" />);
    expect(await screen.findByRole("link", { name: "Agent" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Auditor" })).toBeInTheDocument();
    expect(screen.getByText(/Through the group Night shift/)).toBeInTheDocument();
    expect(screen.queryByText(/else's|Another group's/)).toBeNull();
    unmount();

    permissions = ["people.read"];
    renderWithRouter(<PersonPage id="p-1" />);
    await screen.findByText("Lee Lead");
    expect(screen.queryByText("Roles")).toBeNull();
  });

  it("only shows the manager without people.manage", async () => {
    permissions = ["people.read"];
    renderWithRouter(<PersonPage id="p-1" />);
    expect(await screen.findByText("Lee Lead")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /manager/ })).toBeNull();
  });

  it("removes or replaces the manager", async () => {
    permissions = ["people.manage"];
    renderWithRouter(<PersonPage id="p-1" />);
    expect(await screen.findByRole("button", { name: "Save manager" })).toBeDisabled();
    fireEvent.click(screen.getByRole("button", { name: "Change" }));
    fireEvent.click(screen.getByRole("button", { name: "Remove manager" }));
    expect(mutate).toHaveBeenLastCalledWith(null);

    fireEvent.change(screen.getByPlaceholderText("Name"), { target: { value: "Morgan" } });
    fireEvent.click(screen.getByRole("button", { name: "Find" }));
    fireEvent.click(screen.getByRole("button", { name: "Select" }));
    fireEvent.click(screen.getByRole("button", { name: "Save manager" }));
    expect(mutate).toHaveBeenLastCalledWith("p-3");
  });
});
