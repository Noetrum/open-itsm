import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useRef, useState, type ReactNode } from "react";
import { describe, expect, it } from "vitest";
import { Badge } from "@/components/ui/badge";
import { FormRow } from "@/forms/FormRow";
import { invalidProps } from "@/forms/invalidProps";
import { focusFirstError } from "./focusFirstError";
import { usePageAnnouncements } from "./usePageAnnouncements";

function Page({ path, children }: { path: string; children: ReactNode }) {
  const main = useRef<HTMLElement>(null);
  usePageAnnouncements(main, path);
  return (
    <main ref={main} tabIndex={-1}>
      {children}
    </main>
  );
}

describe("usePageAnnouncements", () => {
  it("names the document after the heading, without its badges and links", () => {
    render(
      <Page path="/work-items/1">
        <h1>
          <span>INC000001</span>
          <span>Printer on fire</span>
          <Badge>New</Badge>
          <a href="/help">Help</a>
        </h1>
      </Page>,
    );
    expect(document.title).toBe("INC000001 Printer on fire · Noetrum");
    expect(document.body).toHaveFocus();
  });

  it("focuses the new page's heading after navigation, once it has loaded", async () => {
    const { rerender } = render(<Page path="/a"><h1>First</h1></Page>);
    await userEvent.click(document.body);
    rerender(<Page path="/b"><p>Loading…</p></Page>);
    rerender(<Page path="/b"><h1>Second</h1></Page>);
    await waitFor(() => expect(screen.getByRole("heading")).toHaveFocus());
    expect(document.title).toBe("Second · Noetrum");
  });

  it("leaves focus at the top for the first page, even when the app redirects to it", async () => {
    const { rerender } = render(<Page path="/"><h1>Home</h1></Page>);
    rerender(<Page path="/work-items"><h1>Work items</h1></Page>);
    await waitFor(() => expect(document.title).toBe("Work items · Noetrum"));
    expect(document.body).toHaveFocus();
  });

  it("leaves focus alone when the person is already using the page", async () => {
    const { rerender } = render(<Page path="/a"><h1>First</h1></Page>);
    await userEvent.click(document.body);
    rerender(<Page path="/b"><input /></Page>);
    screen.getByRole("textbox").focus();
    rerender(<Page path="/b"><input /><h1>Second</h1></Page>);
    await waitFor(() => expect(document.title).toBe("Second · Noetrum"));
    expect(screen.getByRole("textbox")).toHaveFocus();
  });
});

function Form() {
  const [error, setError] = useState<string>();
  return (
    <div onSubmit={focusFirstError}>
      <form
        noValidate
        onSubmit={(e) => {
          e.preventDefault();
          setError("Enter a title.");
        }}
      >
        <input aria-label="Other" />
        <FormRow id="title" label="Title" required message={error}>
          <input id="title" {...invalidProps("title", error)} />
        </FormRow>
        <button type="submit">Save</button>
      </form>
    </div>
  );
}

describe("form mistakes", () => {
  it("moves to the first invalid field, which carries its message", async () => {
    render(<Form />);
    const field = screen.getByRole("textbox", { name: "Title (required)" });
    await userEvent.click(screen.getByRole("button", { name: "Save" }));
    await waitFor(() => expect(field).toHaveFocus());
    expect(field).toBeInvalid();
    expect(field).toHaveAccessibleDescription("Enter a title.");
  });

  it("keeps a field's hint alongside its message", () => {
    expect(invalidProps("body", undefined, "hint")).toEqual({ "aria-invalid": undefined, "aria-describedby": "hint" });
    expect(invalidProps("body", "Too long.", "hint")["aria-describedby"]).toBe("hint body-message");
  });
});
