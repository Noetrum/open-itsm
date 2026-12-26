import { fireEvent, screen, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "@/api/client";
import { CmdbImportPage } from "@/routes/CmdbImportPage";
import { renderWithRouter } from "@/test/renderWithRouter";

const checkMutate = vi.fn();
const saveMutate = vi.fn();
let checkState: { data?: unknown; error?: unknown } = {};
let call = 0;

vi.mock("@/api/queries", () => ({
  useTypes: () => ({ data: [{ key: "server", name: "Server", family: "ConfigurationItem", isAbstract: false }] }),
  useType: () => ({ data: { key: "server", name: "Server", fields: [{ key: "rack", label: "Rack", type: "Text", choices: [] }] } }),
  // The page uses one mutation to check and one to save, in that order.
  useImportConfigurationItems: () => {
    const first = call++ % 2 === 0;
    return first
      ? { mutate: checkMutate, reset: vi.fn(), isPending: false, data: checkState.data, error: checkState.error ?? null }
      : { mutate: saveMutate, reset: vi.fn(), isPending: false, data: undefined, error: null };
  },
}));

const upload = async (text: string) => {
  const input = await screen.findByLabelText("CSV file");
  fireEvent.change(input, { target: { files: [new File([text], "servers.csv", { type: "text/csv" })] } });
};

beforeEach(() => {
  checkMutate.mockReset();
  saveMutate.mockReset();
  checkState = {};
  call = 0;
});

describe("CmdbImportPage", () => {
  it("checks the file first, then imports the valid rows", async () => {
    checkState = { data: { dryRun: true, created: 1, existing: 1, rows: [{ row: 0, outcome: "WouldCreate", id: null }, { row: 1, outcome: "Existing", id: "ci-1" }] } };
    renderWithRouter(<CmdbImportPage />);
    await upload("name,rack,colour\nweb-01,A1,blue\ndb-01,,\n");
    await waitFor(() => expect(checkMutate).toHaveBeenCalled());
    expect(checkMutate.mock.calls[0]?.[0]).toEqual({
      dryRun: true,
      rows: [
        { typeKey: "server", name: "web-01", description: null, status: null, ownerGroupId: null, ext: { rack: "A1" } },
        { typeKey: "server", name: "db-01", description: null, status: null, ownerGroupId: null, ext: {} },
      ],
    });
    expect(await screen.findByText(/won't be imported: colour/)).toBeInTheDocument();

    fireEvent.click(await screen.findByRole("button", { name: "Import 1 item" }));
    expect(saveMutate.mock.calls[0]?.[0]).toMatchObject({ dryRun: false });
    expect(screen.getByText("Already exists; left alone")).toBeInTheDocument();
  });

  it("shows refused rows next to their line and offers no import", async () => {
    checkState = { error: new ApiError(400, { title: "Invalid", status: 400, errors: { "rows[0].ext.rack": ["Rack is required."] } } as never) };
    renderWithRouter(<CmdbImportPage />);
    await upload("name\nweb-01\n");
    expect(await screen.findByText("ext.rack: Rack is required.")).toBeInTheDocument();
    expect(screen.getByText(/Nothing was imported/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Import/ })).toBeNull();
  });

  it("refuses files without a name column before sending anything", async () => {
    renderWithRouter(<CmdbImportPage />);
    await upload("rack\nA1\n");
    expect(await screen.findByText("The file needs a name column.")).toBeInTheDocument();
    expect(checkMutate).not.toHaveBeenCalled();
  });
});
