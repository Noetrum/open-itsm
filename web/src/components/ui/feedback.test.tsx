import { act, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { confirmAction } from "./confirm";
import { ConfirmDialog } from "./ConfirmDialog";
import { toast, toastDuration } from "./toast";
import { Toaster } from "./Toaster";

const question = { title: "Delete the rule?", description: "Its log is kept.", action: "Delete rule" };

function ask() {
  let answer!: Promise<boolean>;
  act(() => {
    answer = confirmAction(question);
  });
  return answer;
}

describe("confirmAction", () => {
  it("resolves with the choice and closes", async () => {
    render(<ConfirmDialog />);
    const yes = ask();
    expect(screen.getByRole("dialog", { name: question.title })).toHaveAccessibleDescription(question.description);
    await userEvent.click(screen.getByRole("button", { name: "Delete rule" }));
    await expect(yes).resolves.toBe(true);
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();

    const no = ask();
    await userEvent.click(screen.getByRole("button", { name: "Cancel" }));
    await expect(no).resolves.toBe(false);
  });

  it("takes Escape as no", async () => {
    render(<ConfirmDialog />);
    const answer = ask();
    // What browsers send a modal dialog for Escape.
    act(() => void screen.getByRole("dialog").dispatchEvent(new Event("cancel", { cancelable: true })));
    await expect(answer).resolves.toBe(false);
  });

  it("answers a question that another one replaces with no", async () => {
    render(<ConfirmDialog />);
    const first = ask();
    const second = ask();
    await expect(first).resolves.toBe(false);
    await userEvent.click(screen.getByRole("button", { name: "Delete rule" }));
    await expect(second).resolves.toBe(true);
  });
});

it("announces a toast in a region that was already there, then takes it away", () => {
  vi.useFakeTimers();
  try {
    render(<Toaster />);
    const region = screen.getByRole("status");
    expect(region).toBeEmptyDOMElement();
    act(() => toast("Rule saved."));
    expect(region).toHaveTextContent("Rule saved.");
    act(() => vi.advanceTimersByTime(toastDuration));
    expect(region).toBeEmptyDOMElement();
  } finally {
    vi.useRealTimers();
  }
});
