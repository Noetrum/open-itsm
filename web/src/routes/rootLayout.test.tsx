import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { renderWithRouter } from "@/test/renderWithRouter";
import { RootLayout } from "./RootLayout";

const state = vi.hoisted(() => ({ permissions: [] as string[], scope: "All", approvals: 0, chats: undefined as object | undefined }));
vi.mock("@/auth/authContext", () => ({ useAuth: () => ({ state: { status: "signedIn", user: { profile: { name: "Ada" } } }, signIn: vi.fn(), signOut: vi.fn() }) }));
vi.mock("@/assignment/MyAssignmentPause", () => ({ MyAssignmentPause: () => null }));
vi.mock("@/theme/ThemeSelect", () => ({ ThemeSelect: () => null }));
vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: state.permissions.map((permission) => ({ permission, scopes: [state.scope] })) } }),
  useCurrentAnnouncements: () => ({ data: [] }),
  useMyApprovals: () => ({ data: Array.from({ length: state.approvals }, () => ({})) }),
  useMyChats: () => ({ data: state.chats }),
  useChatAvailability: () => ({ mutate: vi.fn(), isPending: false, error: null }),
  markChatSeen: vi.fn(),
  useNotificationPreferences: () => ({ data: { emailMuted: [], emailAvailable: true, language: "en" } }),
  useSetNotificationLanguage: () => ({ mutate: vi.fn(), isPending: false, isError: false }),
  useUnreadNotificationCount: () => ({ data: 0 }),
}));

it("links to chats, with how many want attention, once live chat is on", async () => {
  state.permissions = ["workitems.read", "workitems.chat"];
  const { unmount } = renderWithRouter(<RootLayout />);
  await screen.findByRole("link", { name: "Work items" });
  expect(screen.queryByRole("link", { name: /^Chats/ })).not.toBeInTheDocument();
  unmount();
  state.chats = { isEnabled: true, availableUntil: null, items: [{ hasUnseen: true, status: "Waiting" }, { hasUnseen: false, status: "Active" }] };
  renderWithRouter(<RootLayout />);
  expect(await screen.findByRole("link", { name: /^Chats/ })).toHaveTextContent("1");
  state.chats = undefined;
});

describe("the admin menu", () => {
  it("lists only the pages someone may use, grouped, and folds away", async () => {
    state.permissions = ["automation.manage", "roles.read"];
    const user = userEvent.setup();
    renderWithRouter(<RootLayout />);
    const button = await screen.findByRole("button", { name: "Admin" });
    expect(screen.queryByRole("link", { name: "Roles" })).not.toBeInTheDocument();
    await user.click(button);
    expect(within(screen.getByRole("list", { name: "Process" })).getAllByRole("link").map((l) => l.textContent)).toEqual(["Automation"]);
    expect(within(screen.getByRole("list", { name: "System" })).getAllByRole("link").map((l) => l.textContent)).toEqual(["Roles"]);
    await user.click(button);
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
    expect(await screen.findByRole("link", { name: "Work items" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Admin" })).not.toBeInTheDocument();
  });
});

describe("the layout", () => {
  beforeEach(() => {
    state.scope = "All";
    state.approvals = 0;
    localStorage.clear();
  });

  it("gives people with only the portal its few links and no sidebar", async () => {
    state.permissions = ["workitems.read"];
    state.scope = "Own";
    state.approvals = 2;
    renderWithRouter(<RootLayout />);
    const nav = await screen.findByRole("navigation", { name: "Main" });
    expect(within(nav).getAllByRole("link").map((l) => l.getAttribute("href"))).toEqual(["/portal", "/approvals"]);
    expect(within(nav).getByLabelText("2 waiting")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Collapse the sidebar" })).not.toBeInTheDocument();
  });

  it("remembers a collapsed sidebar, whose links keep their names", async () => {
    state.permissions = ["workitems.read", "cmdb.read"];
    const user = userEvent.setup();
    const { unmount } = renderWithRouter(<RootLayout />);
    await user.click(await screen.findByRole("button", { name: "Collapse the sidebar" }));
    unmount();
    renderWithRouter(<RootLayout />);
    expect(await screen.findByRole("button", { name: "Expand the sidebar" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "CMDB" })).toBeInTheDocument();
  });

  it.each(["All", "Own"])("links the product name to the start page (scope: %s)", async (scope) => {
    state.permissions = ["workitems.read"];
    state.scope = scope;
    renderWithRouter(<RootLayout />);
    await screen.findByRole("navigation", { name: "Main" });
    for (const link of screen.getAllByRole("link", { name: "Noetrum" })) expect(link).toHaveAttribute("href", "/");
  });

  it("keeps signing out in the account menu", async () => {
    const user = userEvent.setup();
    renderWithRouter(<RootLayout />);
    await user.click(await screen.findByRole("button", { name: "Account: Ada" }));
    expect(screen.getByRole("button", { name: "Sign out" })).toBeInTheDocument();
  });
});
