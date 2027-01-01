import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { Recurrence, RecurringTicket, SaveRecurringTicketRequest } from "@/api/queries";
import { NewRecurringTicketPage, RecurringTicketPage } from "@/routes/RecurringTicketPage";
import { RecurringTicketsPage } from "@/routes/RecurringTicketsPage";
import { renderWithRouter } from "@/test/renderWithRouter";
import { defaultRecurrence, describeRecurrence, withUnit } from "./recurringModel";

const { save, remove } = vi.hoisted(() => ({ save: vi.fn<(change: { request: SaveRecurringTicketRequest; existing?: object }) => void>(), remove: vi.fn() }));
const saved = () => save.mock.calls[0]?.[0];
const rowOf = async (name: string) => within(await screen.findByRole("row", { name: new RegExp(name) }));

const monthly: Recurrence = { unit: "Month", every: 1, time: "07:30", timeZone: "Europe/London", startsOn: "2027-01-01", endsOn: null, weekdays: ["Tuesday"], dayOfMonth: null, weekOfMonth: 2 };
const patching = {
  id: "r-1",
  name: "Patch the servers",
  isEnabled: true,
  ticket: { typeKey: "service_request", title: "Patch Tuesday", description: null, priority: 2, requesterId: "p-1", assignmentGroupId: "g-1", assigneeId: null, ext: { site: "Leeds" }, category: "servers", dueAt: null },
  requester: { id: "p-1", displayName: "Ann" },
  assignmentGroup: { id: "g-1", key: "ops", name: "Operations" },
  recurrence: monthly,
  dueAfterDays: 3,
  skipWhileOpen: false,
  nextRunAt: "2027-01-12T07:30:00Z",
  lastRunAt: "2026-12-08T07:30:00Z",
  lastTicket: null,
  lastProblem: "Requester must be an active person.",
  etag: '"7"',
} as unknown as RecurringTicket;

vi.mock("@/api/queries", () => ({
  useRecurringTickets: () => ({ isPending: false, isError: false, data: [patching, { ...patching, id: "r-2", name: "Old", isEnabled: false, nextRunAt: null, lastRunAt: null }] }),
  useRecurringTicket: () => ({ isPending: false, isError: false, data: patching }),
  useSaveRecurringTicket: () => ({ mutate: save, isPending: false, error: null }),
  useDeleteRecurringTicket: () => ({ mutate: remove, isPending: false, error: null }),
  useTypes: () => ({ data: [] }),
  useType: (key: string) => ({
    isPending: false,
    isError: false,
    data: { key, name: key, fields: [], rules: [], coreFields: key === "service_request" ? [{ path: "dueAt", label: "Due", kind: "DateTime", choices: [] }] : [] },
  }),
  useGroups: () => ({ data: [{ id: "g-1", name: "Operations" }], isPending: false, isError: false }),
  useGroup: () => ({ data: { members: [] }, isPending: false, isError: false }),
  usePeopleSearch: () => ({ data: [], isPending: false, isError: false }),
}));

beforeEach(() => vi.clearAllMocks());

describe("describeRecurrence", () => {
  const weekly: Recurrence = { ...defaultRecurrence("UTC", new Date(2027, 0, 5)), weekdays: ["Friday", "Monday"] };
  it.each([
    [weekly, "Every week on Monday and Friday at 08:00"],
    [{ ...weekly, every: 2, weekdays: ["Monday", "Tuesday", "Friday"] } as Recurrence, "Every 2 weeks on Monday, Tuesday and Friday at 08:00"],
    [{ ...withUnit(weekly, "Day"), every: 3 }, "Every 3 days at 08:00"],
    [withUnit(weekly, "Month"), "Every month on day 1 at 08:00"],
    [{ ...withUnit(weekly, "Month"), dayOfMonth: 31 }, "Every month on the last day at 08:00"],
    [monthly, "Every month on the second Tuesday at 07:30"],
    [{ ...monthly, weekOfMonth: -1 }, "Every month on the last Tuesday at 07:30"],
  ])("puts %# in words", (recurrence, words) => expect(describeRecurrence(recurrence)).toBe(words));

  it("starts today", () => expect(weekly.startsOn).toBe("2027-01-05"));
});

describe("RecurringTicketsPage", () => {
  it("shows when each is next, and what went wrong", async () => {
    await renderWithRouter(<RecurringTicketsPage />);
    const row = await rowOf("Patch the servers");
    expect(row.getByText("Every month on the second Tuesday at 07:30")).toBeVisible();
    expect(row.getByText("Requester must be an active person.")).toBeVisible();
    expect((await rowOf("Old")).getByText("Off")).toBeVisible();
  });
});

describe("RecurringTicketPage", () => {
  it("saves a changed schedule and keeps the rest of the ticket", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<RecurringTicketPage id="r-1" />);
    await user.selectOptions(await screen.findByLabelText("Which"), "The last");
    await user.clear(screen.getByLabelText(/^Title/));
    await user.type(screen.getByLabelText(/^Title/), "Patch everything");
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(saved()?.existing).toEqual({ id: "r-1", etag: '"7"' });
    expect(saved()?.request).toMatchObject({
      name: "Patch the servers",
      dueAfterDays: 3,
      recurrence: { weekOfMonth: -1, weekdays: ["Tuesday"] },
      ticket: { typeKey: "service_request", title: "Patch everything", priority: 2, requesterId: "p-1", assignmentGroupId: "g-1", ext: { site: "Leeds" }, category: "servers" },
    });
    expect(saved()?.request.ticket).not.toHaveProperty("dueAt");
  });

  it("starts a new one weekly, and asks which days", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<NewRecurringTicketPage />);
    await user.type(await screen.findByLabelText(/^Name/), "Backups");
    await user.click(screen.getByLabelText("Thursday"));
    await user.type(screen.getByLabelText(/^Title/), "Check the backups");
    expect(screen.queryByLabelText(/^Due after/)).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(saved()?.existing).toBeUndefined();
    expect(saved()?.request).toMatchObject({ name: "Backups", isEnabled: true, dueAfterDays: null, recurrence: { unit: "Week", weekdays: ["Monday", "Thursday"] }, ticket: { typeKey: "incident", requesterId: null } });
  });
});
