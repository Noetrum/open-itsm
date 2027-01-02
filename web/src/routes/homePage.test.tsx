import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { createMemoryHistory, createRootRoute, createRoute, createRouter, RouterProvider } from "@tanstack/react-router";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { HomePage } from "@/api/queries";
import { HomePageButton } from "@/reports/HomePageButton";
import { HomeRedirect } from "./HomeRedirect";

const { change, state } = vi.hoisted(() => ({
  change: vi.fn<(home: HomePage) => void>(),
  state: { permissions: [] as { permission: string; scopes: string[] }[], home: undefined as HomePage | undefined, isFetching: false },
}));
vi.mock("@/api/queries", () => ({
  useMe: () => ({ isPending: false, data: { permissions: state.permissions } }),
  useHomePage: () => ({ isFetching: state.isFetching, data: state.home }),
  useSetHomePage: () => ({ mutate: change, isPending: false, error: null }),
}));

const staff = { permission: "workitems.read", scopes: ["All"] };
const reports = { permission: "reports.read", scopes: ["All"] };
const board: HomePage = { page: "Dashboard", dashboardId: "d-1" };

beforeEach(() => {
  change.mockClear();
  Object.assign(state, { permissions: [staff, reports], home: undefined, isFetching: false });
});

function open() {
  const root = createRootRoute();
  const index = createRoute({ getParentRoute: () => root, path: "/", component: HomeRedirect });
  const others = createRoute({ getParentRoute: () => root, path: "$", component: () => null });
  const router = createRouter({ routeTree: root.addChildren([index, others]), history: createMemoryHistory({ initialEntries: ["/"] }) });
  render(<RouterProvider router={router} />);
  return router;
}

describe("the start page", () => {
  it.each([
    ["the chosen dashboard", [staff, reports], board, "/dashboards/d-1"],
    ["the built-in dashboard", [staff, reports], { page: "Overview", dashboardId: null }, "/dashboard"],
    ["work items without a choice", [staff, reports], { page: "Default", dashboardId: null }, "/work-items"],
    ["work items when the choice can't be read", [staff, reports], undefined, "/work-items"],
    ["work items once someone can't see reports any more", [staff], board, "/work-items"],
    ["the portal for everyone else", [], undefined, "/portal"],
  ] as const)("is %s", async (_, permissions, home, path) => {
    Object.assign(state, { permissions, home });
    const router = open();
    await waitFor(() => expect(router.state.location.pathname).toBe(path));
  });

  it("waits for a fresh answer, as the dashboard may be gone", async () => {
    Object.assign(state, { home: board, isFetching: true });
    const router = open();
    expect(await screen.findByRole("status")).toBeInTheDocument();
    expect(router.state.location.pathname).toBe("/");
  });
});

describe("HomePageButton", () => {
  it("makes a dashboard the home page, and stops using it", async () => {
    const user = userEvent.setup();
    state.home = { page: "Default", dashboardId: null };
    const { rerender } = render(<HomePageButton {...board} />);
    await user.click(screen.getByRole("button", { name: "Use as home page" }));
    expect(change).toHaveBeenLastCalledWith(board);
    state.home = board;
    rerender(<HomePageButton {...board} />);
    await user.click(screen.getByRole("button", { name: "Stop using as home page" }));
    expect(change).toHaveBeenLastCalledWith({ page: "Default", dashboardId: null });
  });

  it("doesn't take another dashboard for the home page", () => {
    state.home = board;
    render(<HomePageButton page="Dashboard" dashboardId="d-2" />);
    expect(screen.getByRole("button", { name: "Use as home page" })).toBeInTheDocument();
  });
});
