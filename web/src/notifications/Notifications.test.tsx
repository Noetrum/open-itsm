import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import type { AppNotification } from "@/api/queries";
import { renderWithRouter } from "@/test/renderWithRouter";
import { EmailPreferences } from "./EmailPreferences";
import { NotificationList } from "./NotificationList";

const unread: AppNotification = {
  id: "n1",
  kind: "Replied",
  workItemId: "0190f0a0-0000-7000-8000-000000000001",
  workItemNumber: "INC000042",
  summary: "Nina replied on INC000042",
  itemTitle: "<b>VPN</b> drops",
  excerpt: "Please reconnect.",
  createdAt: "2026-12-01T10:00:00Z",
  readAt: null,
};

describe("NotificationList", () => {
  it("links to the item, marks unread ones and shows text as text", async () => {
    const onOpen = vi.fn();
    renderWithRouter(<NotificationList items={[unread, { ...unread, id: "n2", readAt: "2026-12-01T11:00:00Z", excerpt: null }]} onOpen={onOpen} />);

    const links = await screen.findAllByRole("link", { name: "Nina replied on INC000042" });
    expect(links[0]).toHaveAttribute("href", `/work-items/${unread.workItemId}`);
    expect(screen.getAllByText("Unread:")).toHaveLength(1);
    expect(screen.getAllByText("INC000042: <b>VPN</b> drops")).toHaveLength(2);
    expect(document.querySelector("b")).toBeNull();

    await userEvent.click(links[0]);
    expect(onOpen).toHaveBeenCalledWith(unread);
  });

  it("sends approvers to the approvals page, since they may not be able to open the item", async () => {
    renderWithRouter(<NotificationList items={[{ ...unread, kind: "ApprovalRequested", summary: "REQ000007 needs your approval" }]} onOpen={vi.fn()} />);
    expect(await screen.findByRole("link", { name: "REQ000007 needs your approval" })).toHaveAttribute("href", "/approvals");
  });

  it("says when there's nothing new", () => {
    render(<NotificationList items={[]} onOpen={vi.fn()} />);
    expect(screen.getByText("You're all caught up.")).toBeInTheDocument();
  });
});

describe("EmailPreferences", () => {
  it("checks kinds that are emailed and reports the muted list", async () => {
    const onChange = vi.fn();
    render(<EmailPreferences muted={["Received"]} disabled={false} onChange={onChange} />);

    expect(screen.getByLabelText("My request was received")).not.toBeChecked();
    expect(screen.getByLabelText("My request was resolved")).toBeChecked();

    await userEvent.click(screen.getByLabelText("My request was resolved"));
    expect(onChange).toHaveBeenLastCalledWith(["Received", "Resolved"]);

    await userEvent.click(screen.getByLabelText("My request was received"));
    expect(onChange).toHaveBeenLastCalledWith([]);
  });
});
