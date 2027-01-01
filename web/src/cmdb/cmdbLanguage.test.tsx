import { render, screen } from "@testing-library/react";
import { beforeAll, expect, it, vi } from "vitest";

// Labels are made when a module loads, so the language is loaded before the modules under test.
beforeAll(async () => {
  vi.resetModules();
  await (await import("@/i18n/i18n")).loadLanguage("de");
});

it("puts the other item where the language wants it", async () => {
  const { relationshipPhrase, relationshipText } = await import("./cmdbModel");
  expect(relationshipText("RunsOn", "Incoming", "web-01")).toBe("führt web-01 aus");
  render(<p>{relationshipPhrase("RunsOn", "Incoming", <a href="/cmdb/1">web-01</a>)}</p>);
  expect(screen.getByRole("link", { name: "web-01" }).closest("p")).toHaveTextContent("führt web-01 aus");
});

it("words contracts and licences in the language", async () => {
  const { dateWarning, formatAmount, kindLabel, statusLabel } = await import("./agreementModel");
  const { summarizeLicence } = await import("./licenceModel");
  const open = { kind: "Contract", status: "Open", endsOn: "2027-06-01" } as const;
  expect(dateWarning({ ...open, noticeBy: "2027-01-02" }, "2027-01-01")).toBe("Kündigung innerhalb von 1 Tag");
  expect(dateWarning({ ...open, noticeBy: "2027-01-06" }, "2027-01-01")).toBe("Kündigung innerhalb von 5 Tagen");
  expect(formatAmount({ value: 1200, currency: "EUR", per: "Year" })).toMatch(/^1\.200,00\s€ pro Jahr$/);
  expect([kindLabel("Order"), statusLabel("Order", "Cancelled"), statusLabel("Contract", "Cancelled")]).toEqual(["Bestellung", "Storniert", "Gekündigt"]);
  expect(summarizeLicence({ owned: 1, used: 3, shortfall: 2 }).label).toBe("2 zu wenig");
});

it("translates shipped fields and choices, and leaves an administrator's alone", async () => {
  const { extensionDisplay } = await import("@/forms/extensionDisplay");
  type Fields = Parameters<typeof extensionDisplay>[0];
  const choice = (key: string, label: string, name: string) => ({ key, label, type: "Choice", options: [], choices: [{ key: "a", label: name, isActive: true }] });
  const fields = [choice("environment", "Environment", "Production"), choice("rack", "Rack row", "North")] as unknown as Fields;
  expect(extensionDisplay(fields, { environment: "a", rack: "a" }).map((v) => `${v.label}: ${v.text}`)).toEqual(["Umgebung: Produktion", "Rack row: North"]);
});
