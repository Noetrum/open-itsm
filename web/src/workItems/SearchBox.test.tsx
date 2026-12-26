import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { SearchBox, searchMaxLength } from "./SearchBox";

describe("SearchBox", () => {
  it("searches trimmed text on submit and clears when emptied", async () => {
    const onSearch = vi.fn();
    render(<SearchBox onSearch={onSearch} />);
    const box = screen.getByRole("searchbox", { name: "Search" });
    expect(box).toHaveAttribute("maxlength", String(searchMaxLength));

    await userEvent.type(box, "  printer jam {Enter}");
    expect(onSearch).toHaveBeenLastCalledWith("printer jam");

    await userEvent.clear(box);
    expect(onSearch).toHaveBeenLastCalledWith("");

    await userEvent.type(box, "INC000123");
    await userEvent.click(screen.getByRole("button", { name: "Search" }));
    expect(onSearch).toHaveBeenLastCalledWith("INC000123");
  });
});
