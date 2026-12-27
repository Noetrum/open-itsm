import { fireEvent, screen } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { renderWithRouter } from "@/test/renderWithRouter";
import { PersonPage } from "./PeoplePage";

const mutate = vi.fn();
let permissions: string[] = [];
let managerFromDirectory = false;

vi.mock("@/api/access", () => ({ useSetManager: () => ({ mutate, isPending: false, error: null }) }));
vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: permissions.map((permission) => ({ permission, scopes: ["All"] })) } }),
  usePeopleSearch: () => ({ data: [{ id: "p-3", displayName: "Morgan Manager", isActive: true }], isPending: false, isError: false }),
  usePerson: () => ({ isPending: false, isError: false, data: { id: "p-1", displayName: "Uma User", email: null, kind: "Person", isActive: true, groups: [], manager: { id: "p-2", displayName: "Lee Lead" }, managerFromDirectory } }),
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
