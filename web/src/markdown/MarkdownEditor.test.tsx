import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { describe, expect, it } from "vitest";
import { MarkdownEditor } from "./MarkdownEditor";

function Editor({ initial = "", maxLength, invalid }: { initial?: string; maxLength?: number; invalid?: true }) {
  const [value, setValue] = useState(initial);
  return (
    <>
      <label htmlFor="body">Body</label>
      <MarkdownEditor id="body" label="Body" value={value} maxLength={maxLength} onChange={setValue} aria-invalid={invalid} />
    </>
  );
}

const box = () => screen.getByLabelText<HTMLTextAreaElement>("Body");

describe("MarkdownEditor", () => {
  it("formats the selection from the toolbar and with shortcuts", async () => {
    const user = userEvent.setup();
    render(<Editor initial="Restart the router" />);
    box().setSelectionRange(0, 7);
    await user.click(screen.getByRole("button", { name: "Bold" }));
    expect(box()).toHaveValue("**Restart** the router");
    expect(box()).toHaveFocus();
    await user.keyboard("{Control>}b{/Control}");
    expect(box()).toHaveValue("Restart the router");
  });

  it("continues lists on Enter", async () => {
    const user = userEvent.setup();
    render(<Editor />);
    await user.type(box(), "- one{Enter}two{Enter}{Enter}after");
    expect(box()).toHaveValue("- one\n- two\nafter");
  });

  it("doesn't format past the length limit", async () => {
    const user = userEvent.setup();
    render(<Editor initial="12345" maxLength={8} />);
    box().setSelectionRange(0, 5);
    await user.click(screen.getByRole("button", { name: "Bold" }));
    expect(box()).toHaveValue("12345");
  });

  it("previews safely, alone or next to the text", async () => {
    const user = userEvent.setup();
    render(<Editor initial={"# Steps\n<img src=x>"} />);
    await user.click(screen.getByRole("button", { name: "Preview" }));
    expect(screen.getByRole("heading", { name: "Steps" })).toBeInTheDocument();
    expect(document.querySelector("img")).toBeNull();
    expect(box()).not.toBeVisible();
    expect(screen.getByRole("button", { name: "Bold" })).toBeDisabled();
    await user.click(screen.getByRole("button", { name: "Side by side" }));
    expect(box()).toBeVisible();
    expect(screen.getByRole("region", { name: "Body preview" })).toBeInTheDocument();
  });

  it("shows the text box when it has a mistake", async () => {
    const user = userEvent.setup();
    const { rerender } = render(<Editor />);
    await user.click(screen.getByRole("button", { name: "Preview" }));
    rerender(<Editor invalid />);
    expect(box()).toBeVisible();
  });

  it("moves along the toolbar with the arrow keys", async () => {
    const user = userEvent.setup();
    render(<Editor />);
    await user.tab();
    expect(screen.getByRole("button", { name: "Heading" })).toHaveFocus();
    await user.keyboard("{ArrowRight}");
    expect(screen.getByRole("button", { name: "Bold" })).toHaveFocus();
    await user.keyboard("{End}{ArrowRight}");
    expect(screen.getByRole("button", { name: "Heading" })).toHaveFocus();
  });
});
