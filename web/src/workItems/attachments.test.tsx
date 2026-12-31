import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { formatFileSize } from "./fileSize";
import { WorkItemAttachments } from "./WorkItemAttachments";

const { add, remove, download, confirm, save } = vi.hoisted(() => ({ add: vi.fn(), remove: vi.fn(), download: vi.fn(), confirm: vi.fn(), save: vi.fn() }));
const file = (id: string, fileName: string, visibility: string, canRemove: boolean) => ({
  id, fileName, visibility, canRemove, workItemId: "i-1", size: 2048, sha256: "", createdAt: "2026-12-01T00:00:00Z", uploadedBy: { kind: "Person", displayName: "Ann", personId: "p-1" },
});

vi.mock("@/api/queries", () => ({
  useWorkItemAttachments: () => ({ isPending: false, isError: false, data: [file("f-1", "<b>photo</b>.png", "Public", true), file("f-2", "notes.txt", "Internal", false)] }),
  useAddWorkItemAttachments: () => ({ mutate: add, isPending: false, error: null }),
  useRemoveWorkItemAttachment: () => ({ mutate: remove, isPending: false, error: null }),
  downloadWorkItemAttachment: download,
}));
vi.mock("@/components/ui/confirm", () => ({ confirmAction: confirm }));
vi.mock("@/lib/saveBlob", () => ({ saveBlob: save }));

describe("WorkItemAttachments", () => {
  beforeEach(() => [add, remove, download, confirm, save].forEach((f) => f.mockReset()));

  it("lists files as text and downloads one under its own name", async () => {
    const blob = new Blob(["x"]);
    download.mockResolvedValue(blob);
    render(<WorkItemAttachments workItemId="i-1" canAttach={false} canAttachInternal={false} />);
    expect(document.querySelector("b")).toBeNull();
    expect(screen.getAllByText("Internal")).toHaveLength(1);
    expect(screen.queryByRole("button", { name: "Add files" })).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole("button", { name: "Download notes.txt" }));
    expect(download).toHaveBeenCalledWith("i-1", "f-2");
    await vi.waitFor(() => expect(save).toHaveBeenCalledWith(blob, "notes.txt"));
  });

  it("says why a download failed", async () => {
    download.mockRejectedValue(new Error("File not found."));
    render(<WorkItemAttachments workItemId="i-1" canAttach={false} canAttachInternal={false} />);
    await userEvent.click(screen.getByRole("button", { name: "Download notes.txt" }));
    expect(await screen.findByText("File not found.")).toBeInTheDocument();
  });

  it("adds staff's files as internal unless they choose otherwise, and requesters' as public", async () => {
    const picked = [new File(["a"], "a.txt"), new File(["b"], "b.txt")];
    const { rerender } = render(<WorkItemAttachments workItemId="i-1" canAttach canAttachInternal />);
    await userEvent.upload(screen.getByTestId("file-picker"), picked);
    expect(add).toHaveBeenLastCalledWith({ files: picked, visibility: "Internal" });

    await userEvent.selectOptions(screen.getByLabelText("Who can see new files"), "Public");
    await userEvent.upload(screen.getByTestId("file-picker"), picked);
    expect(add).toHaveBeenLastCalledWith({ files: picked, visibility: "Public" });

    rerender(<WorkItemAttachments key="portal" workItemId="i-1" canAttach canAttachInternal={false} />);
    expect(screen.queryByLabelText("Who can see new files")).not.toBeInTheDocument();
    await userEvent.upload(screen.getByTestId("file-picker"), picked);
    expect(add).toHaveBeenLastCalledWith({ files: picked, visibility: "Public" });
  });

  it("removes only what the server allows, after asking", async () => {
    confirm.mockResolvedValueOnce(false).mockResolvedValueOnce(true);
    render(<WorkItemAttachments workItemId="i-1" canAttach canAttachInternal />);
    expect(screen.queryByRole("button", { name: "Remove notes.txt" })).not.toBeInTheDocument();
    const button = screen.getByRole("button", { name: "Remove <b>photo</b>.png" });
    await userEvent.click(button);
    expect(remove).not.toHaveBeenCalled();
    await userEvent.click(button);
    expect(remove).toHaveBeenCalledWith("f-1");
  });
});

describe("formatFileSize", () => {
  it.each([[1, "1 byte"], [512, "512 bytes"], [1536, "1.5 KB"], [20_480, "20 KB"], [1024 * 1024, "1 MB"], [1024 * 1024 - 1, "1 MB"], [10 * 1024 * 1024, "10 MB"]])("shows %i as %s", (bytes, text) => {
    expect(formatFileSize(bytes)).toBe(text);
  });
});
