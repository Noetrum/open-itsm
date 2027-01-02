import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { expect, it, vi } from "vitest";
import { renderWithRouter } from "@/test/renderWithRouter";
import { Satisfaction } from "./Satisfaction";

const asked = vi.hoisted(() => vi.fn());
vi.mock("@/api/queries", () => ({ useSurveyResults: (...args: unknown[]) => (asked(...args), { isPending: false, isError: false, data: [] }) }));

it("can show only low ratings", async () => {
  renderWithRouter(<Satisfaction satisfaction={{ average: null, answers: 0, scores: [] }} coreType="incident" days={30} />);
  await userEvent.selectOptions(await screen.findByLabelText("Which ratings"), "low");
  expect(asked).toHaveBeenLastCalledWith("incident", 30, 2);
  expect(screen.getByText("No low ratings on tickets you can open.")).toBeInTheDocument();
});
