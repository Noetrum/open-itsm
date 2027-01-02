import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { Agreement, AgreementSummary } from "@/api/queries";
import { ContractPage, ContractsPage, NewContractPage } from "@/routes/ContractPages";
import { SuppliersPage } from "@/routes/SuppliersPage";
import { renderWithRouter } from "@/test/renderWithRouter";
import { AgreementTable } from "./AgreementTable";
import { dateWarning, formatAmount, statusLabel } from "./agreementModel";

const { listed, save, saveSupplier, state } = vi.hoisted(() => ({
  listed: vi.fn<(filter: object) => void>(),
  save: vi.fn<(change: { request: object; existing?: object }) => void>(),
  saveSupplier: vi.fn<(change: { request: object; existing?: object }) => void>(),
  state: { permissions: [] as { permission: string }[] },
}));
const support: Agreement = {
  id: "a-1",
  kind: "Contract",
  name: "Server support",
  reference: "C-77",
  supplier: { id: "s-1", name: "Contoso" },
  status: "Open",
  startsOn: "2026-01-01",
  endsOn: "2027-03-31",
  noticeDays: 30,
  noticeBy: "2027-03-01",
  amount: { value: 1200, currency: "EUR", per: "Year" },
  notes: null,
  items: [{ id: "i-1", name: "srv-01", typeKey: "server", status: "Active", updatedAt: "2026-01-01T00:00:00Z", lastSeenAt: null }],
  updatedAt: "2026-01-01T00:00:00Z",
  version: '"4"',
};
const loaded = <T,>(data: T) => ({ isPending: false, isError: false, isSuccess: true, error: null, data });

vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: state.permissions } }),
  useAgreement: () => loaded(support),
  useAgreements: (filter: object) => (listed(filter), loaded({ items: [support], isTruncated: false })),
  useSaveAgreement: () => ({ mutate: save, isPending: false, error: null }),
  useDeleteAgreement: () => ({ mutate: vi.fn(), isPending: false, error: null }),
  useSuppliers: () =>
    loaded([
      { id: "s-1", name: "Contoso", contact: "0800 1", notes: null, agreements: 1, version: '"1"' },
      { id: "s-2", name: "Fabrikam", contact: null, notes: null, agreements: 0, version: '"2"' },
    ]),
  useSaveSupplier: () => ({ mutate: saveSupplier, isPending: false, error: null }),
  useDeleteSupplier: () => ({ mutate: vi.fn(), isPending: false, error: null }),
}));
vi.mock("./CiPicker", () => ({ CiPicker: ({ onPick }: { onPick: (item: object) => void }) => <button onClick={() => onPick({ id: "i-9", name: "sw-09" })}>Pick one</button> }));

beforeEach(() => {
  vi.clearAllMocks();
  state.permissions = [{ permission: "contracts.read" }, { permission: "contracts.manage" }];
});

describe("dateWarning", () => {
  const open = { kind: "Contract", status: "Open", endsOn: "2027-03-31", noticeBy: "2027-03-01" } as AgreementSummary;
  it.each([
    [open, "2026-12-01", null],
    [open, "2027-02-27", "Notice within 2 days"],
    [open, "2027-03-01", "Notice is due today"],
    [open, "2027-03-02", "Ends soon"],
    [open, "2027-04-01", "Past its end"],
    [{ ...open, status: "Done" } as AgreementSummary, "2027-04-01", null],
    [{ ...open, kind: "Order", noticeBy: null } as AgreementSummary, "2027-03-30", null],
    [{ ...open, kind: "Order", noticeBy: null } as AgreementSummary, "2027-04-01", "Late"],
  ])("on case %#", (agreement, today, words) => expect(dateWarning(agreement, today)).toBe(words));
});

it("puts amounts and statuses in words", () => {
  expect(formatAmount(support.amount)).toBe("€1,200.00 a year");
  expect(formatAmount(null)).toBe("—");
  expect([statusLabel("Order", "Done"), statusLabel("Contract", "Done"), statusLabel("Order", "New")]).toEqual(["Received", "Ended", "New"]);
});

it("lists an agreement with its warning", async () => {
  await renderWithRouter(<AgreementTable agreements={[support]} today="2027-02-20" />);
  expect(within(await screen.findByRole("row", { name: /Server support/ })).getByText("Notice within 9 days")).toBeVisible();
});

describe("the editor", () => {
  it("leaves out the notice period of an order", async () => {
    await renderWithRouter(<NewContractPage />);
    await userEvent.type(await screen.findByLabelText("Notice period in days"), "30");
    await userEvent.selectOptions(screen.getByLabelText("Kind"), "Order");
    expect(screen.queryByLabelText("Notice period in days")).not.toBeInTheDocument();
    await userEvent.type(screen.getByLabelText(/^Name/), "Switches");
    await userEvent.selectOptions(screen.getByLabelText(/^Supplier/), "Fabrikam");
    await userEvent.type(screen.getByLabelText("Amount"), "99.5");
    await userEvent.type(screen.getByLabelText("Currency"), "usd");
    await userEvent.click(screen.getByRole("button", { name: "Pick one" }));
    await userEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(save.mock.calls[0]?.[0].request).toMatchObject({ kind: "Order", supplierId: "s-2", noticeDays: null, amount: { value: 99.5, currency: "USD", per: "Once" }, items: ["i-9"] });
  });

  it("sends the version it was opened with", async () => {
    await renderWithRouter(<ContractPage id="a-1" />);
    await userEvent.click(await screen.findByRole("button", { name: "Edit" }));
    await userEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(save.mock.calls[0]?.[0]).toMatchObject({ existing: { id: "a-1", version: '"4"' }, request: { noticeDays: 30, items: ["i-1"] } });
  });
});

describe("ContractsPage", () => {
  it("narrows the list to a supplier", async () => {
    const change = vi.fn();
    await renderWithRouter(<ContractsPage supplier="s-1" onSupplierChange={change} />);
    expect(await screen.findByLabelText("Supplier")).toHaveDisplayValue("Contoso");
    expect(listed).toHaveBeenLastCalledWith(expect.objectContaining({ supplierId: "s-1" }));
    await userEvent.selectOptions(screen.getByLabelText("Supplier"), "Any supplier");
    expect(change).toHaveBeenCalledWith("");
  });
});

describe("SuppliersPage", () => {
  it("leads from a supplier to what was agreed with it", async () => {
    await renderWithRouter(<SuppliersPage />);
    expect(await screen.findByRole("link", { name: "Contracts and orders with Contoso" })).toHaveAttribute("href", "/cmdb/contracts?supplier=s-1");
    expect(screen.queryByRole("link", { name: /Fabrikam/ })).not.toBeInTheDocument();
  });

  it("offers to delete only suppliers nothing was agreed with", async () => {
    await renderWithRouter(<SuppliersPage />);
    expect(await screen.findByRole("button", { name: "Delete Fabrikam" })).toBeVisible();
    expect(screen.queryByRole("button", { name: "Delete Contoso" })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Edit Contoso" }));
    await userEvent.click(screen.getByRole("button", { name: "Save supplier" }));
    expect(saveSupplier.mock.calls[0]?.[0]).toMatchObject({ existing: { id: "s-1", version: '"1"' }, request: { name: "Contoso", contact: "0800 1" } });
  });

  it("is read-only without the permission", async () => {
    state.permissions = [{ permission: "contracts.read" }];
    await renderWithRouter(<SuppliersPage />);
    await screen.findByText("Contoso");
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
  });
});
