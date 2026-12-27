import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { QueryBuilder } from "./QueryBuilder";

const me = "0190f000-0000-7000-8000-000000000001";
const choice = (key: string, label: string, isActive = true) => ({ key, label, isActive, parentKey: null });
const incident = {
  name: "Incident",
  lifecycle: { statuses: [{ key: "new", label: "New", isActive: true }, { key: "parked", label: "Parked", isActive: false }] },
  coreFields: [{ path: "category", label: "Category", kind: "Choice", parentPath: null, levels: [], maxLength: null, choices: [choice("hardware", "Hardware"), choice("network", "Network")] }],
  fields: [{ key: "regions", label: "Regions", type: "MultiChoice", options: ["emea", "apac"], maxLength: null, choices: [] }],
};

vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: [{ permission: "people.read" }] } }),
  useMyPerson: () => ({ data: { id: me } }),
  useTypes: () => ({
    isPending: false,
    isError: false,
    data: [
      { key: "incident", name: "Incident", family: "WorkItem", parentKey: "work_item", isAbstract: false, isCore: true },
      { key: "server", name: "Server", family: "ConfigurationItem", parentKey: null, isAbstract: false, isCore: true },
    ],
  }),
  useType: () => ({ isPending: false, isError: false, data: incident }),
  useGroups: () => ({ isPending: false, isError: false, data: [{ id: "g1", name: "Network team" }, { id: "g2", name: "Service desk" }] }),
  usePerson: () => ({ data: undefined }),
  usePeopleSearch: () => ({ data: undefined, isPending: false, isError: false }),
}));

const onSearch = vi.fn<(filter: string) => void>();
const searched = () => JSON.parse(onSearch.mock.lastCall?.[0] ?? "null") as unknown;
const run = () => userEvent.click(screen.getByRole("button", { name: "Run search" }));

describe("QueryBuilder", () => {
  beforeEach(() => onSearch.mockReset());

  it("offers a type's own fields once it's chosen, including retired choices", async () => {
    const user = userEvent.setup();
    render(<QueryBuilder initial="true" onSearch={onSearch} />);
    await user.click(screen.getByRole("button", { name: "Add condition" }));
    expect(within(screen.getByLabelText("Condition 1 field")).queryByRole("option", { name: "Category" })).not.toBeInTheDocument();
    expect(within(screen.getByLabelText("Work item type")).queryByRole("option", { name: "Server" })).not.toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText("Work item type"), "incident");
    await user.selectOptions(screen.getByLabelText("Condition 1 field"), "status");
    await user.selectOptions(screen.getByLabelText("Condition 1 operator"), "in");
    await user.click(screen.getByRole("checkbox", { name: "New" }));
    await user.click(screen.getByRole("checkbox", { name: "Parked (retired)" }));
    await run();
    expect(searched()).toEqual({ and: [{ "==": [{ var: "coreTypeKey" }, "incident"] }, { in: [{ var: "status" }, ["new", "parked"]] }] });
  });

  it("nests groups, and picks groups and yourself by name", async () => {
    const user = userEvent.setup();
    render(<QueryBuilder initial={JSON.stringify({ contains: [{ var: "title" }, "vpn"] })} onSearch={onSearch} />);
    await user.click(screen.getByRole("button", { name: "Add group" }));
    await user.selectOptions(screen.getByLabelText("Condition 2.1 field"), "assignmentGroupId");
    await user.selectOptions(screen.getByLabelText("Condition 2.1 operator"), "in");
    await user.click(screen.getByRole("checkbox", { name: "Network team" }));
    await user.click(screen.getByRole("button", { name: "Add condition to group 2" }));
    await user.selectOptions(screen.getByLabelText("Condition 2.2 field"), "assigneeId");
    await user.selectOptions(screen.getByLabelText("Condition 2.2 operator"), "me");
    await run();
    expect(searched()).toEqual({
      and: [{ contains: [{ var: "title" }, "vpn"] }, { or: [{ in: [{ var: "assignmentGroupId" }, ["g1"]] }, { "==": [{ var: "assigneeId" }, me] }] }],
    });

    await user.click(screen.getByRole("button", { name: "Remove group 2" }));
    await user.selectOptions(screen.getByLabelText("Search matches"), "or");
    await run();
    expect(searched()).toEqual({ contains: [{ var: "title" }, "vpn"] });
  });

  it("says which condition needs a value instead of dropping it", async () => {
    const user = userEvent.setup();
    render(<QueryBuilder initial="true" onSearch={onSearch} />);
    await user.click(screen.getByRole("button", { name: "Add condition" }));
    await run();
    expect(screen.getByRole("alert")).toHaveTextContent("Title needs a value");
    expect(onSearch).not.toHaveBeenCalled();
  });

  it("edits the same search as JSON and keeps what it has no controls for", async () => {
    const user = userEvent.setup();
    render(<QueryBuilder initial="true" onSearch={onSearch} />);
    await user.click(screen.getByRole("button", { name: "Edit as JSON" }));
    const json = screen.getByLabelText("Search as JSON Logic");
    await user.clear(json);
    await user.type(json, "{{");
    expect(screen.getByRole("button", { name: "Use the builder" })).toBeDisabled();
    await run();
    expect(screen.getByRole("alert")).toHaveTextContent("isn't valid JSON");

    const filter = { and: [{ ">": [5, { var: "priority" }] }, { "==": [{ var: "priority" }, 1] }] };
    await user.clear(json);
    await user.click(json);
    await user.paste(JSON.stringify(filter));
    await user.click(screen.getByRole("button", { name: "Use the builder" }));
    expect(screen.getByText('{">":[5,{"var":"priority"}]}')).toBeInTheDocument();
    expect(screen.getByLabelText("Condition 2 value")).toHaveValue("1");
    await run();
    expect(searched()).toEqual(filter);
  });
});
