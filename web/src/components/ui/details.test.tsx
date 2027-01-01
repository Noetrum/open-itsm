import { render, screen } from "@testing-library/react";
import { expect, it } from "vitest";
import { Detail, DetailList } from "./details";

it("pairs each label with its value, and shows a dash for none", () => {
  render(
    <DetailList>
      <Detail label="Status">New</Detail>
      <Detail label="Used">{0}</Detail>
      <Detail label="Assignee">{null}</Detail>
      <Detail label="Notes" wide>
        {""}
      </Detail>
    </DetailList>,
  );
  expect(screen.getAllByRole("term").map((e) => e.textContent)).toEqual(["Status", "Used", "Assignee", "Notes"]);
  expect(screen.getAllByRole("definition").map((e) => e.textContent)).toEqual(["New", "0", "—", "—"]);
});
