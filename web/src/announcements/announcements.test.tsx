import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { AnnouncementsPage } from "@/routes/AnnouncementsPage";
import { announcementState } from "./announcementModel";
import { Announcements } from "./Announcements";

const { save, remove, state } = vi.hoisted(() => ({ save: vi.fn(), remove: vi.fn(), state: { current: [] as unknown[], all: [] as unknown[] } }));

vi.mock("@/components/ui/confirm", () => ({ confirmAction: () => Promise.resolve(true) }));
vi.mock("@/api/queries", () => ({
  useCurrentAnnouncements: () => ({ data: state.current }),
  useAnnouncements: () => ({ isPending: false, isError: false, data: state.all, dataUpdatedAt: Date.parse("2027-01-04T10:00:00Z") }),
  useSaveAnnouncement: () => ({ mutate: save, isPending: false, error: null }),
  useDeleteAnnouncement: () => ({ mutate: remove, isPending: false, error: null }),
}));

const outage = { id: "a-1", kind: "Outage", title: "Email is down", body: "We're on it.", showFrom: "2027-01-04T09:00:30Z", showUntil: null, updatedAt: "2027-01-04T09:00:30Z" };

describe("Announcements", () => {
  beforeEach(() => {
    localStorage.clear();
    state.current = [outage];
  });

  it("stays hidden once hidden, until its words change", async () => {
    const first = render(<Announcements />);
    expect(screen.getByRole("heading", { name: "Outage: Email is down" })).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Hide Email is down" }));
    expect(first.container).toBeEmptyDOMElement();
    first.unmount();

    expect(render(<Announcements />).container).toBeEmptyDOMElement();
    state.current = [{ ...outage, updatedAt: "2027-01-04T11:00:00Z" }];
    render(<Announcements />);
    expect(screen.getByText("We're on it.")).toBeInTheDocument();
  });

  it("ignores stored values it can't read", () => {
    localStorage.setItem("noetrum.hidden-announcements", "{broken");
    render(<Announcements />);
    expect(screen.getByText("We're on it.")).toBeInTheDocument();
  });
});

describe("AnnouncementsPage", () => {
  beforeEach(() => {
    save.mockReset();
    remove.mockReset();
    state.all = [{ ...outage, audience: "Everyone", createdAt: outage.showFrom, etag: '"7"' }];
  });

  it("creates one with what was filled in", async () => {
    state.all = [];
    render(<AnnouncementsPage />);
    await userEvent.click(screen.getByRole("button", { name: "New announcement" }));
    await userEvent.selectOptions(screen.getByLabelText("Kind"), "Maintenance");
    await userEvent.selectOptions(screen.getByLabelText("Who sees it"), "Staff only");
    await userEvent.type(screen.getByLabelText(/^Title/), "Failover test");
    await userEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(save.mock.lastCall?.[0]).toEqual({
      request: { kind: "Maintenance", audience: "Staff", title: "Failover test", body: null, showFrom: null, showUntil: null },
      existing: undefined,
    });
  });

  it("keeps the exact start when only the text changes, and ends or deletes the version shown", async () => {
    render(<AnnouncementsPage />);
    expect(screen.getByText("Shown now")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "End Email is down" }));
    expect(save.mock.lastCall?.[0]).toMatchObject({ request: { title: "Email is down", showFrom: outage.showFrom }, existing: { id: "a-1", etag: '"7"' } });
    await userEvent.click(screen.getByRole("button", { name: "Delete Email is down" }));
    expect(remove).toHaveBeenLastCalledWith({ id: "a-1", etag: '"7"' });

    await userEvent.click(screen.getByRole("button", { name: "Edit Email is down" }));
    await userEvent.type(screen.getByLabelText("Text"), " Soon.");
    await userEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(save.mock.lastCall?.[0]).toMatchObject({ request: { body: "We're on it. Soon.", showFrom: outage.showFrom, showUntil: null } });
  });

  it("knows what's shown, still to come and over", () => {
    const now = Date.parse("2027-01-04T10:00:00Z");
    expect(announcementState({ showFrom: "2027-01-04T09:00:00Z", showUntil: null }, now)).toBe("Shown now");
    expect(announcementState({ showFrom: "2027-01-04T11:00:00Z", showUntil: null }, now)).toBe("Scheduled");
    expect(announcementState({ showFrom: "2027-01-03T09:00:00Z", showUntil: "2027-01-04T10:00:00Z" }, now)).toBe("Over");
  });
});
