import type { SearchFamily } from "./searchFields";

const examples: Readonly<Record<SearchFamily, readonly (readonly [string, string])[]>> = {
  WorkItem: [
    ["type:incident", "Incidents, and types derived from them"],
    ["type:incident,problem state:open", "Either type, and not resolved or closed"],
    ["priority<=2 -status:pending", "P1 and P2 that aren't pending"],
    ["assignee:me group:network", "Yours, in a group with “network” in its name"],
    ["watcher:me", "Tickets you watch"],
    ["assignee:none", "Assigned to nobody (* is anybody)"],
    ["updated>7d created:2026-12-01", "Unchanged for a week, created that day"],
    ['title:"vpn down" printer', "Text in one field, and a word anywhere"],
  ],
  ConfigurationItem: [
    ["manufacturer:apple", "“Apple” anywhere in the manufacturer"],
    ["type:server status:active", "Active servers, and types derived from them"],
    ["operating_system:windows,linux", "Either one"],
    ["-manufacturer:dell", "Anything but Dell"],
    ["serial_number:none", "Without a serial number (* is with any)"],
    ["warranty_expires_on:+30d", "Warranty ending in the next 30 days"],
    ["synced>30d", "Not synced for 30 days"],
  ],
};

/** What can be typed in a list's search box, opened on demand. */
export function SearchTips({ family }: { family: SearchFamily }) {
  return (
    <details className="text-sm">
      <summary className="w-fit cursor-pointer text-muted-foreground">Search tips</summary>
      <div className="mt-2 grid gap-3 rounded-lg border p-4">
        <p>
          Type words to find them anywhere, or <code className="font-mono">field:value</code> to search one field. Any field works, by its key or its name, including your own.
        </p>
        <dl className="grid gap-x-4 gap-y-1 sm:grid-cols-[auto_1fr]">
          {examples[family].map(([text, meaning]) => (
            <div key={text} className="contents">
              <dt>
                <code className="font-mono">{text}</code>
              </dt>
              <dd className="text-muted-foreground max-sm:mb-1">{meaning}</dd>
            </div>
          ))}
        </dl>
        <p className="text-muted-foreground">
          Leave no spaces around the operator, and write a name with spaces without them, as in <code className="font-mono">operatingsystem:linux</code>. Quote values with spaces. Numbers and dates also take{" "}
          <code className="font-mono">&lt;</code>, <code className="font-mono">&gt;</code> and ranges such as <code className="font-mono">1..3</code>; days are yours, in your time zone.
        </p>
      </div>
    </details>
  );
}
