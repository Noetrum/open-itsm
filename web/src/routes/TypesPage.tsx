import { CardTitle } from "@/components/ui/card";
import { Link } from "@tanstack/react-router";
import { useCan } from "@/access/useCan";
import type { TypeSummary } from "@/api/configuration";
import { useTypes } from "@/api/queries";
import { Badge } from "@/components/ui/badge";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { familyLabels, typeTree } from "@/configuration/typeModel";
import { HelpLink } from "@/help/HelpLink";
import { PageTitle } from "@/components/ui/PageTitle";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { buttonVariants } from "@/components/ui/button";

const linkButton = buttonVariants();
const families: readonly TypeSummary["family"][] = ["WorkItem", "ConfigurationItem", "Record"];

export function TypesPage() {
  const types = useTypes();
  const canManage = useCan("metadata.manage");
  return (
    <section className="grid gap-6">
      <div className="flex items-end justify-between gap-4">
        <div>
          <PageTitle>
            Types and fields <HelpLink topic="types" />
          </PageTitle>
          <p className="text-sm text-muted-foreground">
            What tickets and configuration items look like. A type has the fields of the type it&apos;s derived from, plus its own.
          </p>
        </div>
        {canManage && (
          <Link to="/types/new" className={linkButton}>
            New type
          </Link>
        )}
      </div>
      {types.isPending ? (
        <Loading />
      ) : types.isError ? (
        <ErrorMessage onRetry={() => void types.refetch()}>{types.error.message}</ErrorMessage>
      ) : (
        families.map((family) => {
          const rows = typeTree(types.data, family);
          if (rows.length === 0) return null;
          return (
            <div key={family} className="grid gap-3">
              <CardTitle>{familyLabels[family]}</CardTitle>
              <Table aria-label={familyLabels[family]}>
                <TableHeader>
                  <TableRow>
                    <TableHead>Type</TableHead>
                    <TableHead>Key</TableHead>
                    <TableHead>Description</TableHead>
                    <TableHead>Kind</TableHead>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {rows.map(({ type, depth }) => (
                    <TableRow key={type.key}>
                      <TableCell style={{ paddingLeft: `${0.75 + depth * 1.5}rem` }}>
                        <Link to="/types/$key" params={{ key: type.key }} className="font-medium underline-offset-4 hover:underline">
                          {type.name}
                        </Link>
                      </TableCell>
                      <TableCell className="font-mono text-xs">{type.key}</TableCell>
                      <TableCell>{type.description ?? "—"}</TableCell>
                      <TableCell>
                        <span className="flex flex-wrap gap-1">
                          <Badge tone={type.isCore ? "neutral" : "accent"}>{type.isCore ? "Built in" : "Yours"}</Badge>
                          {type.isAbstract && <Badge>Groups others</Badge>}
                        </span>
                      </TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            </div>
          );
        })
      )}
    </section>
  );
}
