import { Link, useNavigate } from "@tanstack/react-router";
import { useState } from "react";
import { fieldErrors } from "@/api/problems";
import { useMe } from "@/api/queries";
import { usePermissionCatalog } from "@/api/integrations";
import { useCreateRole, useDeleteRole, useRole, useRoles, useUpdateRole, type Role } from "@/api/access";
import { describeGrants, roleKeyError, toGrantSet, toGrants, type GrantSet } from "@/access/accessModel";
import { GrantsEditor } from "@/access/GrantsEditor";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Input, Select } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HelpLink } from "@/help/HelpLink";

const linkButton = "inline-flex h-9 items-center rounded-md bg-primary px-4 text-sm font-medium text-primary-foreground";
const outlineLink = "inline-flex h-9 items-center rounded-md border border-border px-4 text-sm font-medium hover:bg-muted";

function useHas(permission: string) {
  const me = useMe();
  return me.data?.permissions.some((p) => p.permission === permission) ?? false;
}

function ErrorText({ error }: { error: Error | null }) {
  if (!error) return null;
  const fields = Object.values(fieldErrors(error));
  return (
    <p role="alert" className="text-sm text-destructive">
      {fields.length > 0 ? fields.join(" ") : error.message}
    </p>
  );
}

function RoleBadges({ role }: { role: Role }) {
  return (
    <>
      {role.isBuiltIn ? <Badge>Built in</Badge> : <Badge tone="info">Custom</Badge>}
      {role.isPrivileged && <Badge tone="danger">Privileged</Badge>}
    </>
  );
}

/** Built-in and custom roles with what they grant. */
export function RolesPage() {
  const roles = useRoles();
  const canManage = useHas("roles.manage");

  return (
    <section className="grid gap-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h1 className="text-xl font-semibold">Roles <HelpLink topic="roles" /></h1>
          <p className="text-sm text-muted-foreground">
            What each role allows. Built-in roles can&apos;t change; copy one into a custom role to adjust it. Privileged roles are only assigned with an expiry.
          </p>
        </div>
        <div className="flex flex-wrap gap-2">
          <Link to="/role-assignments" className={outlineLink}>
            Assignments
          </Link>
          <Link to="/groups" className={outlineLink}>
            Groups
          </Link>
          <Link to="/people" className={outlineLink}>
            People
          </Link>
          {canManage && (
            <Link to="/new-role" className={linkButton}>
              New role
            </Link>
          )}
        </div>
      </div>
      {roles.isPending ? (
        <p role="status" className="text-sm text-muted-foreground">Loading…</p>
      ) : roles.isError ? (
        <ErrorText error={roles.error} />
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Role</TableHead>
              <TableHead>Kind</TableHead>
              <TableHead>Grants</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {roles.data.map((r) => (
              <TableRow key={r.key} className="align-top">
                <TableCell>
                  <Link to="/roles/$key" params={{ key: r.key }} className="font-medium text-primary underline-offset-4 hover:underline">
                    {r.name}
                  </Link>
                  <span className="block text-xs text-muted-foreground">{r.description}</span>
                </TableCell>
                <TableCell>
                  <div className="flex flex-wrap gap-1">
                    <RoleBadges role={r} />
                  </div>
                </TableCell>
                <TableCell className="text-xs">{describeGrants(r.grants)}</TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
    </section>
  );
}

export function NewRolePage() {
  const roles = useRoles();
  const catalog = usePermissionCatalog();
  const create = useCreateRole();
  const navigate = useNavigate();
  const [key, setKey] = useState("");
  const [name, setName] = useState("");
  const [description, setDescription] = useState("");
  const [cloneFrom, setCloneFrom] = useState("");
  const [grants, setGrants] = useState<GrantSet>(new Map());
  const [problem, setProblem] = useState<string | null>(null);

  return (
    <section className="mx-auto grid max-w-4xl gap-4">
      <div>
        <Link to="/roles" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
          ← Roles
        </Link>
        <h1 className="mt-1 text-xl font-semibold">New role <HelpLink topic="customRoles" /></h1>
      </div>
      <Card>
        <form
          className="grid gap-3 sm:grid-cols-2"
          onSubmit={(e) => {
            e.preventDefault();
            const keyProblem = roleKeyError(key.trim());
            if (keyProblem) return setProblem(keyProblem);
            setProblem(null);
            create.mutate(
              {
                key: key.trim(),
                name: name.trim(),
                description: description.trim(),
                cloneFrom: cloneFrom || null,
                grants: cloneFrom ? null : toGrants(grants, catalog.data ?? []),
              },
              { onSuccess: (role) => void navigate({ to: "/roles/$key", params: { key: role.key } }) },
            );
          }}
        >
          <div className="grid gap-1.5">
            <Label htmlFor="role-key">Key</Label>
            <Input id="role-key" value={key} required onChange={(e) => setKey(e.target.value)} />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="role-name">Name</Label>
            <Input id="role-name" value={name} required maxLength={100} onChange={(e) => setName(e.target.value)} />
          </div>
          <div className="grid gap-1.5 sm:col-span-2">
            <Label htmlFor="role-description">Description</Label>
            <Input id="role-description" value={description} required maxLength={500} onChange={(e) => setDescription(e.target.value)} />
          </div>
          <div className="grid gap-1.5 sm:col-span-2">
            <Label htmlFor="role-clone">Start from</Label>
            <Select id="role-clone" value={cloneFrom} onChange={(e) => setCloneFrom(e.target.value)}>
              <option value="">Nothing: choose grants below</option>
              {(roles.data ?? []).map((r) => (
                <option key={r.key} value={r.key}>
                  A copy of {r.name}
                </option>
              ))}
            </Select>
            <p className="text-xs text-muted-foreground">A copy gets the role&apos;s grants; edit them after creating it.</p>
          </div>
          {!cloneFrom && (
            <div className="sm:col-span-2">
              {catalog.isError ? <ErrorText error={catalog.error} /> : <GrantsEditor catalog={catalog.data ?? []} value={grants} onChange={setGrants} />}
            </div>
          )}
          {problem && (
            <p role="alert" className="text-sm text-destructive sm:col-span-2">
              {problem}
            </p>
          )}
          <div className="sm:col-span-2">
            <ErrorText error={create.error} />
          </div>
          <div className="sm:col-span-2">
            <Button type="submit" disabled={create.isPending}>
              Create role
            </Button>
          </div>
        </form>
      </Card>
    </section>
  );
}

function EditRole({ role, etag }: { role: Role; etag: string | undefined }) {
  const catalog = usePermissionCatalog();
  const update = useUpdateRole(role.key);
  const remove = useDeleteRole(role.key);
  const navigate = useNavigate();
  const [name, setName] = useState(role.name);
  const [description, setDescription] = useState(role.description);
  const [grants, setGrants] = useState<GrantSet>(() => toGrantSet(role.grants));

  return (
    <Card>
      <form
        className="grid gap-3 sm:grid-cols-2"
        onSubmit={(e) => {
          e.preventDefault();
          update.mutate({ etag, request: { name: name.trim(), description: description.trim(), grants: toGrants(grants, catalog.data ?? []) } });
        }}
      >
        <div className="grid gap-1.5">
          <Label htmlFor="role-name">Name</Label>
          <Input id="role-name" value={name} required maxLength={100} onChange={(e) => setName(e.target.value)} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="role-description">Description</Label>
          <Input id="role-description" value={description} required maxLength={500} onChange={(e) => setDescription(e.target.value)} />
        </div>
        <div className="sm:col-span-2">
          {catalog.isPending ? (
            <p role="status" className="text-sm text-muted-foreground">Loading…</p>
          ) : catalog.isError ? (
            <ErrorText error={catalog.error} />
          ) : (
            <GrantsEditor catalog={catalog.data} value={grants} onChange={setGrants} />
          )}
        </div>
        <div className="sm:col-span-2">
          <ErrorText error={update.error} />
          <ErrorText error={remove.error} />
        </div>
        <div className="flex gap-2 sm:col-span-2">
          <Button type="submit" disabled={update.isPending || catalog.isPending}>
            Save
          </Button>
          <Button
            type="button"
            variant="ghost"
            className="ml-auto text-destructive"
            disabled={remove.isPending}
            onClick={() => {
              if (window.confirm(`Delete ${role.name}? Only roles nobody holds can be deleted.`)) remove.mutate(etag, { onSuccess: () => void navigate({ to: "/roles" }) });
            }}
          >
            Delete role
          </Button>
        </div>
      </form>
    </Card>
  );
}

export function RolePage({ roleKey }: { roleKey: string }) {
  const role = useRole(roleKey);
  const canManage = useHas("roles.manage");

  return (
    <section className="mx-auto grid max-w-4xl gap-4">
      <div>
        <Link to="/roles" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
          ← Roles
        </Link>
        <h1 className="mt-1 flex flex-wrap items-center gap-2 text-xl font-semibold">
          {role.data?.role.name ?? roleKey}
          {role.data && <RoleBadges role={role.data.role} />}
        </h1>
        <code className="text-xs text-muted-foreground">{roleKey}</code>
      </div>
      {role.isPending ? (
        <p role="status" className="text-sm text-muted-foreground">Loading…</p>
      ) : role.isError ? (
        <ErrorText error={role.error} />
      ) : role.data.role.isBuiltIn || !canManage ? (
        <Card className="grid gap-2">
          <p className="text-sm">{role.data.role.description}</p>
          <p className="text-sm">{describeGrants(role.data.role.grants) || "No grants."}</p>
          <div>
            <Link to="/role-assignments" search={{ role: roleKey }} className="text-sm text-primary underline-offset-4 hover:underline">
              Who holds it
            </Link>
          </div>
        </Card>
      ) : (
        // Keyed by ETag so the form restarts from the saved role after each save.
        <EditRole key={role.data.etag} role={role.data.role} etag={role.data.etag} />
      )}
    </section>
  );
}
