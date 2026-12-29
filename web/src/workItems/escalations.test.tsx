import { fireEvent, render, screen } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { Escalation } from "@/api/queries";
import { WorkItemEscalations } from "./WorkItemEscalations";

const state = vi.hoisted(() => ({ list: [] as unknown[], destinations: [] as { id: string; name: string }[], escalate: vi.fn(), cancel: vi.fn() }));

vi.mock("@/api/queries", () => ({
  useEscalations: () => ({ isError: false, data: state.list }),
  useEscalationDestinations: ({ enabled }: { enabled: boolean }) => ({ data: enabled ? state.destinations : undefined }),
  useEscalate: () => ({ mutate: state.escalate, isPending: false, isError: false }),
  useCancelEscalation: () => ({ mutate: state.cancel, isPending: false, isError: false }),
}));

const item = { id: "w-1", title: "VPN down", description: "Drops at nine" };
const escalation = (values: Partial<Escalation>): Escalation => ({
  id: "e-1", destination: "Network (Jira)", status: "Pending", title: "Check <b>this</b>", description: "", requestedBy: "Ann", requestedAt: "2026-12-01T00:00:00Z", problem: null, issue: null, ...values,
});

describe("WorkItemEscalations", () => {
  beforeEach(() => {
    state.list = [];
    state.destinations = [{ id: "d-1", name: "Network (Jira)" }, { id: "d-2", name: "Apps (Jira)" }];
    state.escalate.mockReset();
    state.cancel.mockReset();
  });

  it("stays out of the way without a connector, or for people who can't escalate", () => {
    const { container, rerender } = render(<WorkItemEscalations item={item} canEscalate={false} />);
    expect(container).toBeEmptyDOMElement();
    state.destinations = [];
    rerender(<WorkItemEscalations item={item} canEscalate />);
    expect(container).toBeEmptyDOMElement();
  });

  it("sends the text as the sender left it", () => {
    render(<WorkItemEscalations item={item} canEscalate />);
    fireEvent.click(screen.getByRole("button", { name: "Escalate" }));
    expect(screen.getByLabelText("Title")).toHaveValue("VPN down");
    fireEvent.change(screen.getByLabelText("Send to"), { target: { value: "d-2" } });
    fireEvent.change(screen.getByLabelText("Description"), { target: { value: "Please check" } });
    fireEvent.click(screen.getByRole("button", { name: "Send" }));
    expect(state.escalate).toHaveBeenCalledWith({ destinationId: "d-2", title: "VPN down", description: "Please check" }, expect.anything());
  });

  it("shows the issue with a link and its status, as text", () => {
    state.list = [
      escalation({ status: "Sent", issue: { key: "NET-1", url: "https://jira.example.com/browse/NET-1", status: "In review", state: "InProgress", changedAt: "2026-12-01T00:00:00Z" } }),
      escalation({ id: "e-2", status: "Sent", issue: { key: "NET-2", url: "https://jira.example.com/browse/NET-2", status: "Open", state: "Missing", changedAt: "2026-12-01T00:00:00Z" } }),
      escalation({ id: "e-3", status: "Failed", problem: "Component/s is required." }),
    ];
    render(<WorkItemEscalations item={item} canEscalate={false} />);
    const link = screen.getByRole("link", { name: /NET-1/ });
    expect(link).toHaveAttribute("href", "https://jira.example.com/browse/NET-1");
    expect(link).toHaveAttribute("rel", "noopener noreferrer");
    expect(screen.getByText("In review")).toBeInTheDocument();
    expect(screen.getByText("No longer found (was Open)")).toBeInTheDocument();
    expect(screen.getByText("Component/s is required.")).toBeInTheDocument();
    expect(document.querySelector("b")).toBeNull();
    expect(screen.queryByRole("button")).toBeNull();
  });

  it("withdraws one that's still waiting", () => {
    state.list = [escalation({})];
    render(<WorkItemEscalations item={item} canEscalate />);
    expect(screen.getByText("Waiting to be sent")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Withdraw" }));
    expect(state.cancel).toHaveBeenCalledWith("e-1");
  });
});
