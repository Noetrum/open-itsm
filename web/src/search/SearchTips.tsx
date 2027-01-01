import type { SearchFamily } from "./searchFields";
import { rich, t } from "@/i18n/i18n";

const examples: Readonly<Record<SearchFamily, readonly (readonly [string, string])[]>> = {
  WorkItem: [
    ["type:incident", t("Incidents, and types derived from them")],
    ["type:incident,problem state:open", t("Either type, and not resolved or closed")],
    ["priority<=2 -status:pending", t("P1 and P2 that aren't pending")],
    ["assignee:me group:network", t("Yours, in a group with “network” in its name")],
    ["watcher:me", t("Tickets you watch")],
    ["assignee:none", t("Assigned to nobody (* is anybody)")],
    ["updated>7d created:2026-12-01", t("Unchanged for a week, created that day")],
    ['title:"vpn down" printer', t("Text in one field, and a word anywhere")],
  ],
  ConfigurationItem: [
    ["manufacturer:apple", t("“Apple” anywhere in the manufacturer")],
    ["type:server status:active", t("Active servers, and types derived from them")],
    ["operating_system:windows,linux", t("Either one")],
    ["-manufacturer:dell", t("Anything but Dell")],
    ["serial_number:none", t("Without a serial number (* is with any)")],
    ["warranty_expires_on:+30d", t("Warranty ending in the next 30 days")],
    ["synced>30d", t("Not synced for 30 days")],
  ],
};

const Code = ({ children }: { children: string }) => <code className="font-mono">{children}</code>;

/** What can be typed in a list's search box, opened on demand. */
export function SearchTips({ family }: { family: SearchFamily }) {
  return (
    <details className="text-sm">
      <summary className="w-fit cursor-pointer text-muted-foreground">{t("Search tips")}</summary>
      <div className="mt-2 grid gap-3 rounded-lg border p-4">
        <p>
          {rich("Type words to find them anywhere, or {example} to search one field. Any field works, by its key or its name, including your own.", { example: <Code>{t("field:value")}</Code> })}
        </p>
        <dl className="grid gap-x-4 gap-y-1 sm:grid-cols-[auto_1fr]">
          {examples[family].map(([text, meaning]) => (
            <div key={text} className="contents">
              <dt>
                <Code>{text}</Code>
              </dt>
              <dd className="text-muted-foreground max-sm:mb-1">{meaning}</dd>
            </div>
          ))}
        </dl>
        <p className="text-muted-foreground">
          {rich("Leave no spaces around the operator, and write a name with spaces without them, as in {example}. Quote values with spaces. Numbers and dates also take {less}, {more} and ranges such as {range}; days are yours, in your time zone.", {
            example: <Code>operatingsystem:linux</Code>,
            less: <Code>&lt;</Code>,
            more: <Code>&gt;</Code>,
            range: <Code>1..3</Code>,
          })}
        </p>
      </div>
    </details>
  );
}
