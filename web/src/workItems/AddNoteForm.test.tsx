import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { AddNoteForm } from "./AddNoteForm";

const mutate = vi.fn();

vi.mock("@/api/queries", () => ({
  useAddNote: () => ({ mutate, isPending: false, error: null }),
}));

describe("AddNoteForm", () => {
  beforeEach(() => mutate.mockReset());

  it("starts staff on an internal note", async () => {
    render(<AddNoteForm workItemId="w" canWriteInternal />);
    expect(screen.getByLabelText("Internal")).toBeChecked();

    await userEvent.type(screen.getByLabelText("Internal note"), "Checked the logs");
    await userEvent.click(screen.getByRole("button", { name: "Add note" }));

    expect(mutate).toHaveBeenCalledWith({ body: "Checked the logs", visibility: "Internal" }, expect.anything());
  });

  it("lets staff reply publicly", async () => {
    render(<AddNoteForm workItemId="w" canWriteInternal />);
    await userEvent.click(screen.getByLabelText("Public (requester sees it)"));
    await userEvent.type(screen.getByLabelText("Reply to the requester"), "Fixed");
    await userEvent.click(screen.getByRole("button", { name: "Send reply" }));

    expect(mutate).toHaveBeenCalledWith({ body: "Fixed", visibility: "Public" }, expect.anything());
  });

  it("only offers requesters a public reply and ignores blank notes", async () => {
    render(<AddNoteForm workItemId="w" canWriteInternal={false} />);
    expect(screen.queryByLabelText("Internal")).toBeNull();
    expect(screen.getByRole("button", { name: "Send reply" })).toBeDisabled();

    await userEvent.type(screen.getByLabelText("Reply to the requester"), "   ");
    expect(screen.getByRole("button", { name: "Send reply" })).toBeDisabled();
    expect(mutate).not.toHaveBeenCalled();
  });
});
