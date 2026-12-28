import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { renderWithRouter } from "@/test/renderWithRouter";
import { RootLayout } from "./RootLayout";

const state = vi.hoisted(() => ({ permissions: [] as string[] }));
vi.mock("@/auth/authContext", () => ({ useAuth: () => ({ state: { status: "signedIn", user: { profile: { name: "Ada" } } }, signIn: vi.fn(), signOut: vi.fn() }) }));
vi.mock("@/theme/ThemeSelect", () => ({ ThemeSelect: () => null }));
vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: state.permissions.map((permission) => ({ permission, scopes: [] })) } }),
  useMyApprovals: () => ({ data: [] }),
  useUnreadNotificationCount: () => ({ data: 0 }),
}));

describe("the admin menu", () => {
  it("lists only the pages someone may use, grouped, and closes once one is chosen", async () => {
    state.permissions = ["automation.manage", "roles.read"];
    const user = userEvent.setup();
    renderWithRouter(<RootLayout />);
    const button = await screen.findByRole("button", { name: "Admin" });
    expect(screen.queryByRole("link", { name: "Roles" })).not.toBeInTheDocument();
    await user.click(button);
    expect(within(screen.getByRole("list", { name: "Process" })).getAllByRole("link").map((l) => l.textContent)).toEqual(["Automation"]);
    expect(within(screen.getByRole("list", { name: "System" })).getAllByRole("link").map((l) => l.textContent)).toEqual(["Roles"]);
    await user.click(screen.getByRole("link", { name: "Automation" }));
    expect(screen.queryByRole("link", { name: "Automation" })).not.toBeInTheDocument();
  });

  it("offers types to people who manage only their rules", async () => {
    state.permissions = ["rules.manage"];
    const user = userEvent.setup();
    renderWithRouter(<RootLayout />);
    await user.click(await screen.findByRole("button", { name: "Admin" }));
    expect(within(screen.getByRole("list", { name: "Data" })).getAllByRole("link").map((l) => l.textContent)).toEqual(["Types and fields"]);
  });

  it("isn't there for people without admin pages", async () => {
    state.permissions = ["workitems.read"];
    renderWithRouter(<RootLayout />);
    expect(await screen.findByRole("button", { name: "Sign out" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Admin" })).not.toBeInTheDocument();
  });
});
