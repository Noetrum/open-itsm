import { screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import type { WorkItem } from "@/api/client";
import { renderWithRouter } from "@/test/renderWithRouter";
import { Catalog } from "./Catalog";
import { MyRequests } from "./MyRequests";
import { isStaff, portalCatalog, requestedByFilter, type TypeSummary } from "./portalModel";

const type = (key: string, parentKey: string | null, extra: Partial<TypeSummary> = {}): TypeSummary => ({
  key,
  name: key.replace(/_/g, " "),
  description: null,
  family: "WorkItem",
  parentKey,
  isAbstract: false,
  isCore: false,
  ...extra,
});

const types: TypeSummary[] = [
  type("work_item", null, { isAbstract: true, isCore: true }),
  type("incident", "work_item", { isCore: true, name: "Incident" }),
  type("service_request", "work_item", { isCore: true, name: "Service Request" }),
  type("task", "work_item", { isCore: true }),
  type("change", "work_item", { isCore: true }),
  type("laptop_request", "service_request", { name: "Laptop request", description: "A new or replacement laptop" }),
  type("access_request", "service_request", { name: "Access request" }),
  type("abstract_request", "service_request", { isAbstract: true }),
  type("security_incident", "incident", { name: "Security incident" }),
  type("server", null, { family: "ConfigurationItem" }),
];

describe("portalCatalog", () => {
  it("offers concrete incident and request types, the core type first", () => {
    const sections = portalCatalog(types);
    expect(sections.map((s) => s.title)).toEqual(["Report an issue", "Request something"]);
    expect(sections[0].types.map((t) => t.key)).toEqual(["incident", "security_incident"]);
    expect(sections[1].types.map((t) => t.key)).toEqual(["service_request", "access_request", "laptop_request"]);
  });

  it("leaves out sections with nothing to offer and survives broken parent chains", () => {
    const cyclic = [type("a", "b"), type("b", "a")];
    expect(portalCatalog(cyclic)).toEqual([]);
  });
});

describe("isStaff", () => {
  const me = (scopes: string[]) => ({ subject: "x", name: null, roles: [], permissions: [{ permission: "workitems.read", scopes }] });

  it("is true only for people who can read items beyond their own", () => {
    expect(isStaff(me(["Own"]))).toBe(false);
    expect(isStaff(me(["Own", "Group"]))).toBe(true);
    expect(isStaff(me(["All"]))).toBe(true);
    expect(isStaff({ subject: "x", name: null, roles: [], permissions: [] })).toBe(false);
    expect(isStaff(undefined)).toBe(false);
  });
});

it("filters on the requester", () => {
  expect(JSON.parse(requestedByFilter("p-1"))).toEqual({ and: [{ "==": [{ var: "requesterId" }, "p-1"] }, { "!=": [{ var: "coreTypeKey" }, "task"] }] });
});

describe("Catalog", () => {
  it("links each type to the portal form", async () => {
    renderWithRouter(<Catalog sections={portalCatalog(types)} />);
    const link = await screen.findByRole("link", { name: "Laptop request" });
    expect(link).toHaveAttribute("href", "/portal/new?type=laptop_request");
    expect(screen.getByText(/A new or replacement laptop/)).toBeInTheDocument();
  });
});

describe("MyRequests", () => {
  const item = {
    id: "0190f0a0-0000-7000-8000-000000000001",
    number: "INC000042",
    title: "<img src=x onerror=alert(1)>",
    statusLabel: "In progress",
    updatedAt: "2026-12-01T11:00:00Z",
  } as WorkItem;

  it("lists requests with status, titles as text", async () => {
    renderWithRouter(<MyRequests items={[item]} />);
    const link = await screen.findByRole("link", { name: /INC000042/ });
    expect(link).toHaveAttribute("href", `/portal/requests/${item.id}`);
    expect(link).toHaveTextContent("<img src=x onerror=alert(1)>");
    expect(document.querySelector("img")).toBeNull();
    expect(screen.getByText("In progress")).toBeInTheDocument();
  });

  it("says when there are none", async () => {
    renderWithRouter(<MyRequests items={[]} />);
    expect(await screen.findByText("You haven't raised any requests yet.")).toBeInTheDocument();
  });
});
