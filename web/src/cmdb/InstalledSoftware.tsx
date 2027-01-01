import { Link } from "@tanstack/react-router";
import { useState } from "react";
import { useItemSoftware } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { ErrorMessage } from "@/components/ui/states";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { locale } from "@/i18n/i18n";

const dateFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium" });

/** A Linux server can have thousands of packages. */
const shownAtFirst = 20;

/** What a device last said is installed on it. Shows nothing for items that never reported software. */
export function InstalledSoftware({ id }: { id: string }) {
  const software = useItemSoftware(id);
  const [filter, setFilter] = useState("");
  const [showAll, setShowAll] = useState(false);

  if (software.isPending) return null;
  if (software.isError) {
    return (
      <Card className="grid gap-3">
        <h2 className="font-semibold">Installed software</h2>
        <ErrorMessage onRetry={() => void software.refetch()}>{software.error.message}</ErrorMessage>
      </Card>
    );
  }

  const { items, reportedAt, source } = software.data;
  if (!reportedAt) return null;
  const wanted = filter.trim().toLowerCase();
  const matching = wanted ? items.filter((i) => i.name.toLowerCase().includes(wanted) || i.publisher?.toLowerCase().includes(wanted)) : items;
  const shown = showAll ? matching : matching.slice(0, shownAtFirst);

  return (
    <Card className="grid gap-3">
      <div>
        <h2 className="font-semibold">Installed software ({items.length})</h2>
        <p className="text-sm text-muted-foreground">
          Reported by {source} on {dateFormat.format(new Date(reportedAt))}.
        </p>
      </div>
      {items.length > shownAtFirst && (
        <div className="grid gap-1.5">
          <Label htmlFor="software-filter">Filter by name or publisher</Label>
          <Input id="software-filter" type="search" className="w-80 max-w-full" value={filter} onChange={(e) => setFilter(e.target.value)} />
        </div>
      )}
      {matching.length === 0 ? (
        <p className="text-sm text-muted-foreground">{wanted ? "No software matches." : "Nothing is installed."}</p>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Name</TableHead>
              <TableHead>Version</TableHead>
              <TableHead>Publisher</TableHead>
              <TableHead>First seen</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {shown.map((entry) => (
              <TableRow key={`${entry.softwareId} ${entry.version ?? ""}`}>
                <TableCell>
                  <Link to="/cmdb/software/$id" params={{ id: entry.softwareId }} className="underline-offset-4 hover:underline">
                    {entry.name}
                  </Link>
                </TableCell>
                <TableCell>{entry.version ?? "—"}</TableCell>
                <TableCell>{entry.publisher ?? "—"}</TableCell>
                <TableCell>{dateFormat.format(new Date(entry.firstSeenAt))}</TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
      {matching.length > shown.length && (
        <div>
          <Button size="sm" variant="outline" onClick={() => setShowAll(true)}>
            Show all {matching.length}
          </Button>
        </div>
      )}
    </Card>
  );
}
