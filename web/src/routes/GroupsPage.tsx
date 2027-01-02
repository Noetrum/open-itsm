import { Link, useNavigate } from "@tanstack/react-router";
import { useState } from "react";
import { fieldErrors } from "@/api/problems";
import { HeldRoles } from "@/access/HeldRoles";
import { useGroups, useMe } from "@/api/queries";
import { useChangeGroupMember, useCreateGroup, useGroupDetail } from "@/api/access";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { PersonPicker, type PickedPerson } from "@/workItems/PersonPicker";
import { HelpLink } from "@/help/HelpLink";
import { PageTitle } from "@/components/ui/PageTitle";
import { Loading } from "@/components/ui/states";
import { rich, t } from "@/i18n/i18n";

function useCanManageGroups() {
  const me = useMe();
  return me.data?.permissions.some((p) => p.permission === "groups.manage") ?? false;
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

function NewGroupForm({ onClose }: { onClose: () => void }) {
  const create = useCreateGroup();
  const navigate = useNavigate();
  const [key, setKey] = useState("");
  const [name, setName] = useState("");
  const [externalId, setExternalId] = useState("");

  return (
    <Card>
      <form
        className="grid gap-3 sm:grid-cols-3"
        onSubmit={(e) => {
          e.preventDefault();
          create.mutate(
            { key: key.trim(), name: name.trim(), description: null, externalId: externalId.trim() || null },
            { onSuccess: (group) => void navigate({ to: "/groups/$id", params: { id: group.id } }) },
          );
        }}
      >
        <div className="grid gap-1.5">
          <Label htmlFor="group-key">{t("Key")}</Label>
          <Input id="group-key" value={key} required onChange={(e) => setKey(e.target.value)} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="group-name">{t("Name")}</Label>
          <Input id="group-name" value={name} required onChange={(e) => setName(e.target.value)} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="group-external">{t("Sign-in group (optional)")}</Label>
          <Input id="group-external" value={externalId} onChange={(e) => setExternalId(e.target.value)} />
          <p className="text-xs text-muted-foreground">{t("People whose sign-in carries this group join automatically.")}</p>
        </div>
        <div className="sm:col-span-3">
          <ErrorText error={create.error} />
        </div>
        <div className="flex gap-2 sm:col-span-3">
          <Button type="submit" disabled={create.isPending}>
            {t("Create group")}
          </Button>
          <Button type="button" variant="ghost" onClick={onClose}>
            {t("Cancel")}
          </Button>
        </div>
      </form>
    </Card>
  );
}

/** Groups: assignment queues and the people in them. */
export function GroupsPage() {
  const groups = useGroups();
  const canManage = useCanManageGroups();
  const [adding, setAdding] = useState(false);

  return (
    <section className="grid gap-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <Link to="/roles" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
            {t("← Roles")}
          </Link>
          <PageTitle className="mt-1">{t("Groups")} <HelpLink topic="groups" /></PageTitle>
          <p className="text-sm text-muted-foreground">{t("Teams that work items are assigned to. Group scopes in roles cover their members' groups.")}</p>
        </div>
        {canManage && !adding && <Button onClick={() => setAdding(true)}>{t("New group")}</Button>}
      </div>
      {adding && <NewGroupForm onClose={() => setAdding(false)} />}
      {groups.isPending ? (
        <Loading />
      ) : groups.isError ? (
        <ErrorText error={groups.error} />
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>{t("Group")}</TableHead>
              <TableHead>{t("Sign-in group")}</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {groups.data.map((g) => (
              <TableRow key={g.id}>
                <TableCell>
                  <Link to="/groups/$id" params={{ id: g.id }} className="font-medium text-primary underline-offset-4 hover:underline">
                    {g.name}
                  </Link>
                  <code className="block text-xs text-muted-foreground">{g.key}</code>
                </TableCell>
                <TableCell className="text-xs">{g.externalId ?? <span className="text-muted-foreground">{t("None")}</span>}</TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
    </section>
  );
}

export function GroupPage({ id }: { id: string }) {
  const group = useGroupDetail(id);
  const canManage = useCanManageGroups();
  const change = useChangeGroupMember(id);
  const [person, setPerson] = useState<PickedPerson | null>(null);

  return (
    <section className="mx-auto grid max-w-4xl gap-4">
      <div>
        <Link to="/groups" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
          {t("← Groups")}
        </Link>
        <PageTitle className="mt-1">{group.data?.name ?? t("Group")}</PageTitle>
        {group.data?.externalId && (
          <p className="text-xs text-muted-foreground">
            {rich("Linked to identity provider group {id}", { id: <code>{group.data.externalId}</code> })}
          </p>
        )}
      </div>
      {group.isPending ? (
        <Loading />
      ) : group.isError ? (
        <ErrorText error={group.error} />
      ) : (
        <Card className="grid gap-3">
          <CardTitle>{t("Members")}</CardTitle>
          {group.data.members.length === 0 ? (
            <p className="text-sm">{t("No members.")}</p>
          ) : (
            <ul className="grid gap-1">
              {group.data.members.map((m) => (
                <li key={m.personId} className="flex items-center gap-2 text-sm">
                  {m.displayName}
                  {m.source === "IdentityProvider" && <Badge>{t("From identity provider")}</Badge>}
                  {canManage && m.source === "Manual" && (
                    <Button size="sm" variant="ghost" className="ml-auto" disabled={change.isPending} onClick={() => change.mutate({ personId: m.personId, add: false })}>
                      {t("Remove")}
                    </Button>
                  )}
                </li>
              ))}
            </ul>
          )}
          {canManage && (
            <form
              className="flex flex-wrap items-end gap-2"
              onSubmit={(e) => {
                e.preventDefault();
                if (person) change.mutate({ personId: person.id, add: true }, { onSuccess: () => setPerson(null) });
              }}
            >
              <div className="grid gap-1.5">
                <Label htmlFor="member-person">{t("Add a person")}</Label>
                <PersonPicker id="member-person" value={person} onChange={setPerson} />
              </div>
              <Button type="submit" variant="outline" disabled={!person || change.isPending}>
                {t("Add")}
              </Button>
            </form>
          )}
          <p className="text-xs text-muted-foreground">{t("Members from the identity provider are managed there.")}</p>
          <ErrorText error={change.error} />
        </Card>
      )}
      <HeldRoles groupIds={[id]} />
    </section>
  );
}
