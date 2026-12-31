import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "@/api/client";
import { WatchingWithoutAccess, WorkItemWatchers } from "./WorkItemWatchers";

const { change, state } = vi.hoisted(() => ({
  change: vi.fn(),
  state: { watchers: { watching: false, people: null as null | { id: string; displayName: string }[], canManage: false, canAddWithoutAccess: false }, stopped: false, error: null as null | Error },
}));

vi.mock("@/api/queries", () => ({
  useWorkItemWatchers: () => ({ isPending: false, isError: false, data: state.watchers }),
  useChangeWatcher: () => ({ mutate: change, isPending: false, isSuccess: state.stopped, error: state.error }),
  usePeopleSearch: (text: string) => ({ isPending: false, isError: false, data: text ? [{ id: "p-2", displayName: "Bo", isActive: true }] : [] }),
  useMe: () => ({ data: { permissions: [{ permission: "people.read" }] } }),
}));

describe("WorkItemWatchers", () => {
  beforeEach(() => {
    change.mockReset();
    state.watchers = { watching: false, people: null, canManage: false, canAddWithoutAccess: false };
    state.stopped = false;
    state.error = null;
  });

  it("starts and stops watching", async () => {
    const { rerender } = render(<WorkItemWatchers workItemId="i-1" portal={false} />);
    await userEvent.click(screen.getByRole("button", { name: "Watch" }));
    expect(change).toHaveBeenLastCalledWith({ watch: true });
    expect(screen.queryByLabelText("Add someone")).not.toBeInTheDocument();

    state.watchers = { ...state.watchers, watching: true };
    rerender(<WorkItemWatchers workItemId="i-1" portal={false} />);
    await userEvent.click(screen.getByRole("button", { name: "Stop watching" }));
    expect(change).toHaveBeenLastCalledWith({ watch: false });
  });

  it("lets those who may choose who else watches", async () => {
    state.watchers = { watching: false, people: [{ id: "p-1", displayName: "Ann" }], canManage: true, canAddWithoutAccess: false };
    render(<WorkItemWatchers workItemId="i-1" portal={false} />);
    await userEvent.click(screen.getByRole("button", { name: "Remove Ann as a watcher" }));
    expect(change).toHaveBeenLastCalledWith({ watch: false, personId: "p-1" });

    await userEvent.type(screen.getByLabelText("Add someone"), "bo{Enter}");
    await userEvent.click(await screen.findByRole("button", { name: "Select" }));
    expect(change).toHaveBeenLastCalledWith({ watch: true, personId: "p-2" });
  });

  it("starts over after adding someone, and says why someone can't be added", async () => {
    state.watchers = { watching: false, people: [], canManage: true, canAddWithoutAccess: false };
    const { rerender } = render(<WorkItemWatchers workItemId="i-1" portal={false} />);
    await userEvent.type(screen.getByLabelText("Add someone"), "bo{Enter}");
    expect(await screen.findByText("Bo")).toBeInTheDocument();

    state.error = new ApiError(400, { title: "One or more validation errors occurred.", errors: { personId: ["They can't open it."] } });
    rerender(<WorkItemWatchers workItemId="i-1" portal={false} />);
    expect(screen.getByText("They can't open it.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Select" })).toBeInTheDocument();

    state.error = null;
    state.watchers = { ...state.watchers, people: [{ id: "p-2", displayName: "Bo" }] };
    rerender(<WorkItemWatchers workItemId="i-1" portal={false} />);
    expect(screen.queryByRole("button", { name: "Select" })).not.toBeInTheDocument();
    expect(screen.getByLabelText("Add someone")).toHaveValue("");
  });

  it("shows only your own choice in the portal, and why a change was refused", () => {
    state.watchers = { watching: true, people: [{ id: "p-1", displayName: "Ann" }], canManage: true, canAddWithoutAccess: false };
    state.error = new Error("At most 50 people can follow a work item.");
    render(<WorkItemWatchers workItemId="i-1" portal />);
    expect(screen.getByRole("button", { name: "Stop watching" })).toBeInTheDocument();
    expect(screen.queryByText("Ann")).not.toBeInTheDocument();
    expect(screen.queryByLabelText("Add someone")).not.toBeInTheDocument();
    expect(screen.getByText("At most 50 people can follow a work item.")).toBeInTheDocument();
  });

  it("says when people who can't open the ticket may be added", () => {
    state.watchers = { watching: false, people: [], canManage: true, canAddWithoutAccess: false };
    const { rerender } = render(<WorkItemWatchers workItemId="i-1" portal={false} />);
    expect(screen.queryByText(/people who can't open this ticket/)).not.toBeInTheDocument();
    state.watchers = { ...state.watchers, canAddWithoutAccess: true };
    rerender(<WorkItemWatchers workItemId="i-1" portal={false} />);
    expect(screen.getByText(/people who can't open this ticket/)).toBeInTheDocument();
  });

  it("lets a watcher who can't open the ticket stop, and shows others nothing", async () => {
    const { container, rerender } = render(<WatchingWithoutAccess workItemId="i-1" />);
    expect(container).toBeEmptyDOMElement();

    state.watchers = { ...state.watchers, watching: true };
    rerender(<WatchingWithoutAccess workItemId="i-1" />);
    await userEvent.click(screen.getByRole("button", { name: "Stop watching" }));
    expect(change).toHaveBeenLastCalledWith({ watch: false });

    state.stopped = true;
    rerender(<WatchingWithoutAccess workItemId="i-1" />);
    expect(screen.getByRole("status")).toHaveTextContent("You no longer watch this ticket.");
  });
});
