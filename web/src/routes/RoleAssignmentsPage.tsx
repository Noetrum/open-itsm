import { Link } from "@tanstack/react-router";
import { useState } from "react";
import { fieldErrors } from "@/api/problems";
import { useGroups, useMe } from "@/api/queries";
import { useAssignRole, useRevokeRoleAssignment, useRoleAssignments, useRoles } from "@/api/access";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Input, Select } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { PersonPicker, type PickedPerson } from "@/workItems/PersonPicker";
import { expiryFrom } from "@/access/accessModel";
import { HelpLink } from "@/help/HelpLink";
import { PageTitle } from "@/components/ui/PageTitle";
import { EmptyState, Loading } from "@/components/ui/states";
import { confirmAction } from "@/components/ui/confirm";
import { ShieldCheck } from "lucide-react";
import { locale } from "@/i18n/i18n";

const dateFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium", timeStyle: "short" });

function ErrorText({ error }: { error: Error | null }) {
  if (!error) return null;
  const fields = Object.values(fieldErrors(error));
  return (
    <p role="alert" className="text-sm text-destructive">
      {fields.length > 0 ? fields.join(" ") : error.message}
    </p>
  );
}

function AssignForm({ initialRole }: { initialRole: string }) {
  const roles = useRoles();
  const groups = useGroups();
  const assign = useAssignRole();
  const [roleKey, setRoleKey] = useState(initialRole);
  const [target, setTarget] = useState<"person" | "group">("person");
  const [person, setPerson] = useState<PickedPerson | null>(null);
  const [groupId, setGroupId] = useState("");
  const [expires, setExpires] = useState("");
  const [reason, setReason] = useState("");
  const [problem, setProblem] = useState<string | null>(null);
  const chosenRole = (roles.data ?? []).find((r) => r.key === (roleKey || roles.data?.[0]?.key));

  return (
    <Card>
      <form
        className="grid gap-3 sm:grid-cols-2"
        onSubmit={(e) => {
          e.preventDefault();
          if (!chosenRole) return;
          const expiresAt = expiryFrom(expires);
          if (chosenRole.isPrivileged && !expiresAt) return setProblem(`${chosenRole.name} is privileged, so the assignment needs an expiry.`);
          if (target === "person" && !person) return setProblem("Choose a person.");
          if (target === "group" && !groupId) return setProblem("Choose a group.");
          setProblem(null);
          assign.mutate(
            {
              roleKey: chosenRole.key,
              personId: target === "person" ? (person?.id ?? null) : null,
              groupId: target === "group" ? groupId : null,
              expiresAt: expiresAt ?? null,
              reason: reason.trim() || null,
            },
            {
              onSuccess: () => {
                setPerson(null);
                setReason("");
              },
            },
          );
        }}
      >
        <div className="grid gap-1.5">
          <Label htmlFor="assign-role">Role</Label>
          <Select id="assign-role" value={chosenRole?.key ?? ""} onChange={(e) => setRoleKey(e.target.value)}>
            {(roles.data ?? []).map((r) => (
              <option key={r.key} value={r.key}>
                {r.name}
                {r.isPrivileged ? " (privileged)" : ""}
              </option>
            ))}
          </Select>
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="assign-target">To</Label>
          <Select id="assign-target" value={target} onChange={(e) => setTarget(e.target.value === "group" ? "group" : "person")}>
            <option value="person">A person</option>
            <option value="group">A group</option>
          </Select>
        </div>
        {target === "person" ? (
          <div className="grid gap-1.5">
            <Label htmlFor="assign-person">Person</Label>
            <PersonPicker id="assign-person" value={person} onChange={setPerson} />
          </div>
        ) : (
          <div className="grid gap-1.5">
            <Label htmlFor="assign-group">Group</Label>
            {groups.isError && <ErrorText error={groups.error} />}
            <Select id="assign-group" value={groupId} onChange={(e) => setGroupId(e.target.value)}>
              <option value="">Choose…</option>
              {(groups.data ?? []).map((g) => (
                <option key={g.id} value={g.id}>
                  {g.name}
                </option>
              ))}
            </Select>
          </div>
        )}
        <div className="grid gap-1.5">
          <Label htmlFor="assign-expires">Expires{chosenRole?.isPrivileged ? "" : " (optional)"}</Label>
          <Input id="assign-expires" type="datetime-local" value={expires} required={chosenRole?.isPrivileged ?? false} onChange={(e) => setExpires(e.target.value)} />
        </div>
        <div className="grid gap-1.5 sm:col-span-2">
          <Label htmlFor="assign-reason">Reason (optional)</Label>
          <Input id="assign-reason" value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
        </div>
        {problem && (
          <p role="alert" className="text-sm text-destructive sm:col-span-2">
            {problem}
          </p>
        )}
        <div className="sm:col-span-2">
          <ErrorText error={assign.error} />
        </div>
        <div className="sm:col-span-2">
          <Button type="submit" disabled={assign.isPending || !chosenRole}>
            Assign
          </Button>
        </div>
      </form>
    </Card>
  );
}

/** Who holds which role, and since when until when. People with roles.assign assign and revoke. */
export function RoleAssignmentsPage({ role = "" }: { role?: string }) {
  const me = useMe();
  const canAssign = me.data?.permissions.some((p) => p.permission === "roles.assign") ?? false;
  const roles = useRoles();
  const [roleKey, setRoleKey] = useState(role);
  const [includeExpired, setIncludeExpired] = useState(false);
  const groups = useGroups();
  const [groupId, setGroupId] = useState("");
  const [person, setPerson] = useState<PickedPerson | null>(null);
  const assignments = useRoleAssignments({ roleKey: roleKey || undefined, personId: person?.id, groupId: groupId || undefined, includeExpired: includeExpired || undefined });
  const revoke = useRevokeRoleAssignment();

  return (
    <section className="grid gap-4">
      <div>
        <Link to="/roles" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
          ← Roles
        </Link>
        <PageTitle className="mt-1">Role assignments <HelpLink topic="roleAssignments" /></PageTitle>
        <p className="text-sm text-muted-foreground">Roles held directly by people and groups. Roles that come from sign-in groups are mapped by configuration.</p>
      </div>
      {canAssign && <AssignForm initialRole={role} />}
      <div className="flex flex-wrap items-end gap-3">
        <div className="grid gap-1.5">
          <Label htmlFor="filter-role">Role</Label>
          <Select id="filter-role" value={roleKey} onChange={(e) => setRoleKey(e.target.value)}>
            <option value="">Any</option>
            {(roles.data ?? []).map((r) => (
              <option key={r.key} value={r.key}>
                {r.name}
              </option>
            ))}
          </Select>
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="filter-group">Held by group</Label>
          <Select
            id="filter-group"
            value={groupId}
            onChange={(e) => {
              setGroupId(e.target.value);
              // An assignment is for one or the other.
              setPerson(null);
            }}
          >
            <option value="">Any</option>
            {(groups.data ?? []).map((g) => (
              <option key={g.id} value={g.id}>
                {g.name}
              </option>
            ))}
          </Select>
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="filter-person">Held by person</Label>
          <PersonPicker
            id="filter-person"
            value={person}
            onChange={(picked) => {
              setPerson(picked);
              setGroupId("");
            }}
          />
        </div>
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={includeExpired} onChange={(e) => setIncludeExpired(e.target.checked)} />
          Include expired
        </label>
      </div>
      {assignments.isPending ? (
        <Loading />
      ) : assignments.isError ? (
        <ErrorText error={assignments.error} />
      ) : assignments.data.length === 0 ? (
        <EmptyState icon={ShieldCheck}>No assignments.</EmptyState>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Role</TableHead>
              <TableHead>Holder</TableHead>
              <TableHead>Expires</TableHead>
              <TableHead>Assigned by</TableHead>
              <TableHead><span className="sr-only">Actions</span></TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {assignments.data.map((a) => (
              <TableRow key={a.id} className="align-top">
                <TableCell>
                  {a.roleName}
                  {a.isPrivileged && (
                    <Badge tone="danger" className="ml-1">
                      Privileged
                    </Badge>
                  )}
                </TableCell>
                <TableCell>
                  {a.person ? a.person.name : a.group ? `Group: ${a.group.name}` : "—"}
                  {a.reason && <span className="block text-xs text-muted-foreground">{a.reason}</span>}
                </TableCell>
                <TableCell className="text-xs">
                  {a.expiresAt ? dateFormat.format(new Date(a.expiresAt)) : "Never"}
                  {!a.isActive && <Badge className="ml-1">Expired</Badge>}
                </TableCell>
                <TableCell className="text-xs">
                  {a.assignedBy.name}
                  <span className="block text-muted-foreground">{dateFormat.format(new Date(a.createdAt))}</span>
                </TableCell>
                <TableCell>
                  {canAssign && a.isActive && (
                    <Button
                      size="sm"
                      variant="ghost"
                      className="text-destructive"
                      disabled={revoke.isPending}
                      onClick={async () => {
                        if (await confirmAction({ title: `Revoke ${a.roleName} from ${a.person?.name ?? a.group?.name ?? "this holder"}?`, action: "Revoke" })) revoke.mutate(a.id);
                      }}
                    >
                      Revoke
                    </Button>
                  )}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
      <ErrorText error={revoke.error} />
    </section>
  );
}
