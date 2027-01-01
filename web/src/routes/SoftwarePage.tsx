import { CiStatusBadge } from "@/cmdb/CiStatusBadge";
import { Link } from "@tanstack/react-router";
import { AppWindow } from "lucide-react";
import { useState } from "react";
import { ApiError } from "@/api/client";
import { useSoftware, useSoftwareItems, useSoftwareList } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Select } from "@/components/ui/input";
import { PageTitle } from "@/components/ui/PageTitle";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HelpLink } from "@/help/HelpLink";
import { SearchBox } from "@/workItems/SearchBox";
import { useTypeName } from "@/workItems/useTypeNames";
import { locale, plural, t } from "@/i18n/i18n";

const dateFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium" });

function LoadMore({ query }: { query: { hasNextPage: boolean; isFetchingNextPage: boolean; fetchNextPage: () => unknown } }) {
  if (!query.hasNextPage) return null;
  return (
    <Button variant="outline" disabled={query.isFetchingNextPage} onClick={() => void query.fetchNextPage()}>
      {query.isFetchingNextPage ? t("Loading…") : t("Load more")}
    </Button>
  );
}

function BackLink({ to, children }: { to: "/cmdb" | "/cmdb/software"; children: string }) {
  return (
    <Link to={to} className="text-sm text-muted-foreground underline-offset-4 hover:underline">
      ← {children}
    </Link>
  );
}

/** Every program that devices reported, with how many have it. */
export function SoftwareListPage({ q, onSearch }: { q: string; onSearch: (q: string) => void }) {
  const software = useSoftwareList(q);
  const rows = software.data?.pages.flatMap((p) => p.items) ?? [];

  return (
    <section className="grid gap-4">
      <div>
        <BackLink to="/cmdb">{t("Configuration items")}</BackLink>
        <PageTitle className="mt-1">{t("Installed software")}</PageTitle>
        <p className="text-sm text-muted-foreground">
          {t("What device agents and collectors found on configuration items that aren't retired.")} <HelpLink topic="cmdbSoftware" />
        </p>
      </div>
      <SearchBox id="software-search" initial={q} onSearch={onSearch} placeholder={t("Name or publisher")} />
      {software.isError ? (
        <ErrorMessage onRetry={() => void software.refetch()}>{software.error.message}</ErrorMessage>
      ) : software.isPending ? (
        <Loading />
      ) : rows.length === 0 ? (
        <EmptyState icon={AppWindow}>{q ? t("No software matches.") : t("No device has reported its software yet.")}</EmptyState>
      ) : (
        <>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>{t("Name")}</TableHead>
                <TableHead>{t("Publisher")}</TableHead>
                <TableHead>{t("Installed on")}</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {rows.map((s) => (
                <TableRow key={s.id}>
                  <TableCell>
                    <Link to="/cmdb/software/$id" params={{ id: s.id }} className="font-medium underline-offset-4 hover:underline">
                      {s.name}
                    </Link>
                  </TableCell>
                  <TableCell>{s.publisher ?? "—"}</TableCell>
                  <TableCell>{plural(s.devices, "{count} device", "{count} devices")}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
          <LoadMore query={software} />
        </>
      )}
    </section>
  );
}

/** One program: its versions, and the devices that have it. */
export function SoftwarePage({ id }: { id: string }) {
  const software = useSoftware(id);
  // Undefined is any version; empty is an unknown one.
  const [version, setVersion] = useState<string | undefined>(undefined);
  const items = useSoftwareItems(id, version);
  const typeName = useTypeName();

  if (software.isPending) return <Loading />;
  if (software.isError) {
    return <ErrorMessage>{software.error instanceof ApiError && software.error.status === 404 ? t("This software doesn't exist.") : software.error.message}</ErrorMessage>;
  }

  const { name, publisher, devices, versions } = software.data;
  const rows = items.data?.pages.flatMap((p) => p.items) ?? [];

  return (
    <section className="grid gap-4">
      <div>
        <BackLink to="/cmdb/software">{t("Installed software")}</BackLink>
        <PageTitle className="mt-1">{name}</PageTitle>
        <p className="text-sm text-muted-foreground">
          {publisher ? `${publisher} · ` : ""}{plural(devices, "on {count} device", "on {count} devices")}
        </p>
      </div>
      {versions.length > 0 && (
        <label className="grid w-fit gap-1.5 text-sm font-semibold text-label">
          {t("Version")}
          {/* The prefix keeps an unknown version apart from any. */}
          <Select value={version === undefined ? "" : `v${version}`} onChange={(e) => setVersion(e.target.value === "" ? undefined : e.target.value.slice(1))}>
            <option value="">{t("Any")}</option>
            {versions.map((v) => (
              <option key={v.version ?? ""} value={`v${v.version ?? ""}`}>
                {v.version ?? t("Unknown|version")} ({v.devices})
              </option>
            ))}
          </Select>
        </label>
      )}
      {items.isError ? (
        <ErrorMessage onRetry={() => void items.refetch()}>{items.error.message}</ErrorMessage>
      ) : items.isPending ? (
        <Loading />
      ) : rows.length === 0 ? (
        <EmptyState icon={AppWindow}>{t("No device has it any more.")}</EmptyState>
      ) : (
        <>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>{t("Device")}</TableHead>
                <TableHead>{t("Type")}</TableHead>
                <TableHead>{t("Status")}</TableHead>
                <TableHead>{t("Version")}</TableHead>
                <TableHead>{t("First seen")}</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {rows.map((d) => (
                <TableRow key={d.itemId}>
                  <TableCell>
                    <Link to="/cmdb/$id" params={{ id: d.itemId }} className="font-medium underline-offset-4 hover:underline">
                      {d.name}
                    </Link>
                  </TableCell>
                  <TableCell>{typeName(d.typeKey)}</TableCell>
                  <TableCell>
                    <CiStatusBadge status={d.status} />
                  </TableCell>
                  <TableCell>{d.version ?? "—"}</TableCell>
                  <TableCell>{dateFormat.format(new Date(d.firstSeenAt))}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
          <LoadMore query={items} />
        </>
      )}
    </section>
  );
}
