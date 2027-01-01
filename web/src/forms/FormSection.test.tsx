import { render, screen, within } from "@testing-library/react";
import { Tags } from "lucide-react";
import { describe, expect, it } from "vitest";
import { Input } from "@/components/ui/input";
import { FormAlert } from "./FormAlert";
import { FormRow } from "./FormRow";
import { FormSection } from "./FormSection";

describe("FormSection", () => {
  it("is a group named by its title alone, with its fields inside", () => {
    render(
      <FormSection title="Classification" icon={Tags} description="What it's about.">
        <FormRow id="category" label="Category">
          <Input id="category" />
        </FormRow>
      </FormSection>,
    );
    const group = screen.getByRole("group", { name: "Classification" });
    expect(within(group).getByLabelText("Category")).toBeInTheDocument();
    expect(within(group).getByText("What it's about.")).toBeInTheDocument();
  });
});

describe("FormRow", () => {
  it("keeps the label, hint and message of a checkbox beside its label", () => {
    render(
      <FormRow id="major" label="Major incident" hint="Tells the managers." message="Not allowed." inline>
        <input id="major" type="checkbox" aria-describedby="major-message" />
      </FormRow>,
    );
    expect(screen.getByRole("checkbox", { name: "Major incident" })).toHaveAccessibleDescription("Not allowed.");
    expect(screen.getByText("Tells the managers.")).toBeInTheDocument();
  });
});

describe("FormAlert", () => {
  it("announces why the form wasn't saved", () => {
    render(<FormAlert>Someone else changed this.</FormAlert>);
    expect(screen.getByRole("alert")).toHaveTextContent("Someone else changed this.");
  });
});
