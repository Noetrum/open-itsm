import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { Licence } from "@/api/queries";
import { LicencePage, LicencesPage, NewLicencePage } from "@/routes/LicencePages";
import { renderWithRouter } from "@/test/renderWithRouter";
import { summarizeLicence } from "./licenceModel";

const { save, state } = vi.hoisted(() => ({
  save: vi.fn<(change: { request: object; existing?: object }) => void>(),
  state: { permissions: [] as { permission: string }[] },
}));
const visio = {
  id: "l-1",
  name: "Visio",
  notes: null,
  owned: 2,
  used: 5,
  shortfall: 3,
  expiresOn: "2027-06-30",
  purchases: [{ quantity: 2, startsOn: null, expiresOn: "2027-06-30", reference: "PO-1" }],
  products: [{ id: "s-1", name: "Visio 2024", publisher: "Contoso", devices: 5 }],
  updatedAt: "2027-01-01T00:00:00Z",
  version: '"3"',
} as unknown as Licence;
const loaded = <T,>(data: T) => ({ isPending: false, isError: false, isSuccess: true, error: null, data });

vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: state.permissions } }),
  useLicences: () => loaded([{ ...visio, products: 1 }, { id: "l-2", name: "Site editor", owned: null, used: 40, shortfall: 0, expiresOn: null, products: 1 }]),
  useLicence: () => loaded(visio),
  useSaveLicence: () => ({ mutate: save, isPending: false, error: null }),
  useDeleteLicence: () => ({ mutate: vi.fn(), isPending: false, error: null }),
  useSoftwareList: () => loaded({ pages: [{ items: [{ id: "s-1", name: "Visio 2024", publisher: "Contoso", devices: 5 }, { id: "s-2", name: "Visio Viewer", publisher: null, devices: 1 }] }] }),
}));

beforeEach(() => {
  vi.clearAllMocks();
  state.permissions = [{ permission: "licences.read" }, { permission: "licences.manage" }];
});

it.each([
  [{ owned: 2, used: 5, shortfall: 3 }, "3 too few"],
  [{ owned: 5, used: 5, shortfall: 0 }, "Enough"],
  [{ owned: null, used: 5, shortfall: 0 }, "Enough"],
  [{ owned: 9, used: 5, shortfall: 0 }, "4 left"],
])("sums up %o", (licence, label) => expect(summarizeLicence(licence).label).toBe(label));

describe("LicencesPage", () => {
  it("shows which licences fall short", async () => {
    await renderWithRouter(<LicencesPage />);
    expect(within(await screen.findByRole("row", { name: /Visio/ })).getByText("3 too few")).toBeVisible();
    expect(within(screen.getByRole("row", { name: /Site editor/ })).getByText("Any number")).toBeVisible();
    expect(screen.getByText(/1 licence is used on more devices/)).toBeVisible();
  });

  it("offers changes only to people who may make them", async () => {
    state.permissions = [{ permission: "licences.read" }];
    await renderWithRouter(<LicencesPage />);
    await screen.findByText("Visio");
    expect(screen.queryByRole("link", { name: "New licence" })).not.toBeInTheDocument();
  });
});

describe("the licence editor", () => {
  it("saves the programs and purchases chosen", async () => {
    await renderWithRouter(<NewLicencePage />);
    await userEvent.type(await screen.findByLabelText(/^Name/), "Viewer");
    await userEvent.type(screen.getByLabelText("Find a program"), "visio");
    await userEvent.click(await screen.findByRole("button", { name: "Add Visio Viewer" }));
    await userEvent.clear(screen.getByLabelText("Purchase 1 devices"));
    await userEvent.click(screen.getByRole("button", { name: "Add a purchase" }));
    await userEvent.type(screen.getByLabelText("Purchase 2 reference"), "PO-7");
    await userEvent.click(screen.getByRole("button", { name: "Save licence" }));
    expect(save.mock.calls[0]?.[0]).toEqual({
      request: {
        name: "Viewer",
        notes: null,
        products: ["s-2"],
        purchases: [
          { quantity: null, startsOn: null, expiresOn: null, reference: null },
          { quantity: 1, startsOn: null, expiresOn: null, reference: "PO-7" },
        ],
      },
    });
  });

  it("sends the version it was opened with", async () => {
    await renderWithRouter(<LicencePage id="l-1" />);
    await userEvent.click(await screen.findByRole("button", { name: "Edit" }));
    await userEvent.click(screen.getByRole("button", { name: "Remove Visio 2024" }));
    await userEvent.click(screen.getByRole("button", { name: "Save licence" }));
    expect(save.mock.calls[0]?.[0]).toMatchObject({ existing: { id: "l-1", version: '"3"' }, request: { products: [] } });
  });
});
