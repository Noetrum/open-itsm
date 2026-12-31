import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { ApiError } from "@/api/client";
import { SearchTips } from "./SearchTips";
import { listError, nothingMatches } from "./searchText";

describe("search text", () => {
  it("shows what's wrong with the search rather than the general message", () => {
    expect(listError(new ApiError(400, { title: "One or more validation errors occurred.", errors: { q: ["'priority' is a number, not 'high'."] } }))).toBe("'priority' is a number, not 'high'.");
    expect(listError(new Error("Offline"))).toBe("Offline");
  });

  it("hints at a misspelt field only when there's something like one", () => {
    expect(nothingMatches("vpn down")).toBe('Nothing matches "vpn down".');
    expect(nothingMatches("printer manufactuer:apple")).toContain("check its spelling");
    expect(nothingMatches("note: this")).not.toContain("spelling");
  });

  it("gives examples for the list it's on", () => {
    render(<SearchTips family="ConfigurationItem" />);
    expect(screen.getByText("manufacturer:apple")).toBeInTheDocument();
    expect(screen.queryByText("type:incident")).not.toBeInTheDocument();
  });
});
