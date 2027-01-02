import { afterEach, describe, expect, it } from "vitest";
import type { ResolvedType } from "@/api/client";
import type { FieldDefinition, ValueList } from "@/api/configuration";
import { loadLanguage } from "@/i18n/i18n";
import { buildList, toRows, translatesValues } from "./listModel";
import { localizeList, localizeType, toFieldTexts, toFieldTranslations } from "./translations";
import { buildField, toFieldInput } from "./typeModel";

const size = {
  key: "size", label: "Size", description: "How big", type: "Choice", declaredOn: "incident", isRequired: false, requiredWhen: null, options: ["s", "m"], referenceTypeKey: null, maxLength: null, isIndexed: false, listKey: null,
  choices: [{ key: "s", label: "s", isActive: true, translations: { de: "klein" } }, { key: "m", label: "m", isActive: true }],
  translations: { de: { label: "Größe", options: { s: "klein" } }, fr: { label: "Taille", description: "La taille" } },
} satisfies ResolvedType["fields"][number];
const type: ResolvedType = {
  key: "incident", name: "Incident", description: null, family: "WorkItem", parentKey: "work_item", isAbstract: false, isCore: true, lineage: ["work_item", "incident"], fields: [size], rules: [], warnings: [], lifecycle: null,
  coreFields: [{ path: "category", label: "Category", kind: "Choice", listKey: "incident_category", parentPath: null, levels: [], maxLength: null, requiredToResolve: false, choices: [{ key: "vpn", label: "VPN", isActive: true, translations: { de: "Fernzugang" } }], notBeforePath: null }],
};
const list: ValueList = {
  key: "sites", name: "Sites", description: null, isCore: false, usedBy: [], parentListKey: null,
  values: [{ key: "hq", label: "Head office", sortOrder: 10, isActive: true, stateCategory: null, parentKey: null, translations: { de: "Zentrale" } }],
};

afterEach(() => loadLanguage("en"));

describe("localizeType", () => {
  it("shows what's translated, and the rest as written", async () => {
    await loadLanguage("de");
    const { fields: [field], coreFields: [category] } = localizeType(type);
    expect(field).toMatchObject({ label: "Größe", description: "How big", options: ["s", "m"] });
    expect(field?.choices.map((c) => [c.key, c.label])).toEqual([["s", "klein"], ["m", "m"]]);
    expect(category?.choices[0]?.label).toBe("Fernzugang");
    expect(localizeList(list).values[0]?.label).toBe("Zentrale");
  });

  it("shows everything as written in a language without translations", async () => {
    await loadLanguage("es");
    expect(localizeType(type).fields[0]).toMatchObject({ label: "Size", description: "How big" });
    expect(localizeList(list).values[0]?.label).toBe("Head office");
  });
});

describe("a field's translations", () => {
  const saved: FieldDefinition = { ...size, typeKey: "incident", sortOrder: 0 };

  it("go through the form unchanged", () => expect(buildField(toFieldInput(saved), saved)).toMatchObject({ request: { translations: size.translations } }));

  it("leave out blanks, options that are gone and help for a field without any", () => {
    const input = toFieldInput(saved);
    const { translations } = input;
    const changed = { ...input, description: " ", translations: { ...translations, label: { de: " " }, options: { ...translations.options, gone: { de: "weg" } } } };
    const built = buildField(changed, saved);
    expect("request" in built && built.request.translations).toEqual({ de: { options: { s: "klein" } } });
  });

  it("take options named like something every object has", () => {
    expect(toFieldTranslations(toFieldTexts({}), ["constructor"])).toEqual({});
    const named = { de: { options: { constructor: "Bauleiter" } } };
    expect(toFieldTranslations(toFieldTexts(named), ["constructor"])).toEqual(named);
  });
});

describe("a list's translations", () => {
  const input = { name: "Sites", description: "", rows: toRows(list), isStatusList: false };

  it("are sent when the form offers them, and otherwise left for the server to keep", () => {
    expect(buildList({ ...input, isTranslatable: true })).toMatchObject({ list: { items: [{ translations: { de: "Zentrale" } }] } });
    expect(buildList({ ...input, isTranslatable: false })).not.toHaveProperty("list.items.0.translations");
  });

  it("aren't offered where the server names the values", () => {
    expect(translatesValues(undefined, false)).toBe(true);
    expect(translatesValues({ ...list, usedBy: ["field incident.site", "knowledge article categories"] }, false)).toBe(true);
    expect(translatesValues({ ...list, usedBy: ["service catalog categories"] }, false)).toBe(false);
    expect(translatesValues(list, true)).toBe(false);
  });
});
