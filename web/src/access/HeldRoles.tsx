import { Link } from "@tanstack/react-router";
import { useRoleAssignments } from "@/api/access";
import { useMe } from "@/api/queries";
import { Badge } from "@/components/ui/badge";
import { Card, CardTitle } from "@/components/ui/card";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { formatDateTime } from "@/lib/dates";

interface HeldRolesProps {
  /** Whose roles: a person's own and those of their groups, or a group's. */
  personId?: string;
  groupIds: readonly string[];
}

/** The roles a person or group holds now. Hidden from people who can't see role assignments. */
export function HeldRoles(props: HeldRolesProps) {
  const canRead = useMe().data?.permissions.some((p) => p.permission === "roles.read") ?? false;
  return canRead ? <Roles {...props} /> : null;
}

function Roles({ personId, groupIds }: HeldRolesProps) {
  // A person's groups hold roles too, so the whole list is read once rather than a query for each group.
  const assignments = useRoleAssignments({});
  const held = (assignments.data ?? []).filter((a) => (a.person ? a.person.id === personId : a.group !== null && groupIds.includes(a.group.id)));
  return (
    <Card className="grid gap-3">
      <div>
        <CardTitle>Roles</CardTitle>
        <p className="text-xs text-muted-foreground">
          Roles that sign-in groups get from the server&apos;s configuration aren&apos;t listed.
        </p>
      </div>
      {assignments.isPending ? (
        <Loading />
      ) : assignments.isError ? (
        <ErrorMessage onRetry={() => void assignments.refetch()}>{assignments.error.message}</ErrorMessage>
      ) : held.length === 0 ? (
        <p className="text-sm">None assigned.</p>
      ) : (
        <ul className="grid gap-2 text-sm">
          {held.map((a) => (
            <li key={a.id}>
              <Link to="/roles/$key" params={{ key: a.roleKey }} className="text-primary underline-offset-4 hover:underline">
                {a.roleName}
              </Link>
              {a.isPrivileged && (
                <Badge tone="danger" className="ml-1">
                  Privileged
                </Badge>
              )}
              <span className="block text-xs text-muted-foreground">
                {[personId && a.group && `Through the group ${a.group.name}`, a.expiresAt ? `Until ${formatDateTime(a.expiresAt)}` : "Doesn't expire"].filter(Boolean).join(" · ")}
              </span>
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}
