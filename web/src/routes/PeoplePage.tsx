import { Link } from "@tanstack/react-router";
import { useState } from "react";
import { HeldRoles } from "@/access/HeldRoles";
import { useSetManager } from "@/api/access";
import { fieldErrors } from "@/api/problems";
import { useMe, usePeopleSearch, usePerson } from "@/api/queries";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { HelpLink } from "@/help/HelpLink";
import { PersonPicker, type PickedPerson } from "@/workItems/PersonPicker";
import { SearchBox } from "@/workItems/SearchBox";
import { PageTitle } from "@/components/ui/PageTitle";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { t } from "@/i18n/i18n";

const back = "text-sm text-muted-foreground underline-offset-4 hover:underline";

/** Finds people. They come from sign-in or a directory sync, so there's nothing to add here. */
export function PeoplePage() {
  const [search, setSearch] = useState("");
  const found = usePeopleSearch(search);

  return (
    <section className="grid gap-4">
      <div>
        <Link to="/roles" className={back}>
          {t("← Roles")}
        </Link>
        <PageTitle className="mt-1">
          {t("People")} <HelpLink topic="people" />
        </PageTitle>
        <p className="text-sm text-muted-foreground">{t("People appear when they first sign in, or earlier if they're synced from a directory. Open someone to see their groups and set their manager.")}</p>
      </div>
      <SearchBox id="people-search" label={t("Find a person")} onSearch={setSearch} placeholder={t("Name")} />
      {search !== "" &&
        (found.isPending ? (
          <p className="text-sm text-muted-foreground">{t("Searching…")}</p>
        ) : found.isError ? (
          <ErrorMessage onRetry={() => void found.refetch()}>{found.error.message}</ErrorMessage>
        ) : found.data.length === 0 ? (
          <p className="text-sm text-muted-foreground">{t("No matching people.")}</p>
        ) : (
          <ul className="divide-y divide-border rounded-md border border-border bg-background shadow-sm">
            {found.data.map((p) => (
              <li key={p.id} className="flex items-center gap-3 px-4 py-3">
                <Link to="/people/$id" params={{ id: p.id }} className="font-medium text-primary underline-offset-4 hover:underline">
                  {p.displayName}
                </Link>
                {!p.isActive && <Badge>{t("Inactive")}</Badge>}
              </li>
            ))}
          </ul>
        ))}
    </section>
  );
}

function ManagerEditor({ personId, current }: { personId: string; current: PickedPerson | null }) {
  const save = useSetManager(personId);
  const [picked, setPicked] = useState<PickedPerson | null>(current);
  const message = save.error ? (fieldErrors(save.error).managerId ?? save.error.message) : undefined;
  return (
    <form
      className="grid gap-3"
      onSubmit={(e) => {
        e.preventDefault();
        save.mutate(picked?.id ?? null);
      }}
    >
      <PersonPicker id="manager" value={picked} onChange={setPicked} />
      {message && (
        <p role="alert" className="text-sm text-destructive">
          {message}
        </p>
      )}
      <div>
        <Button type="submit" size="sm" disabled={save.isPending || picked?.id === current?.id}>
          {picked === null && current !== null ? t("Remove manager") : t("Save manager")}
        </Button>
      </div>
    </form>
  );
}

export function PersonPage({ id }: { id: string }) {
  const person = usePerson(id);
  const me = useMe();
  const canManage = me.data?.permissions.some((p) => p.permission === "people.manage") ?? false;

  if (person.isPending) return <Loading />;
  if (person.isError) {
    return (
      <ErrorMessage onRetry={() => void person.refetch()}>{person.error.message}</ErrorMessage>
    );
  }

  const { displayName, email, isActive, groups, manager, managerFromDirectory, kind } = person.data;
  return (
    <section className="mx-auto grid max-w-2xl gap-4">
      <div>
        <Link to="/people" className={back}>
          {t("← People")}
        </Link>
        <PageTitle className="mt-1">
          {displayName}
          {!isActive && <Badge>{t("Inactive")}</Badge>}
        </PageTitle>
        {email && <p className="text-sm text-muted-foreground">{email}</p>}
      </div>
      {kind === "Person" && (
        <Card className="grid gap-3">
          <div>
            <CardTitle>{t("Manager")}</CardTitle>
            <p className="text-xs text-muted-foreground">{t("Asked to approve this person's requests when a catalog item needs their manager's approval.")}</p>
            {managerFromDirectory && (
              <p className="mt-1 text-xs text-muted-foreground">
                {t("Set by the directory sync, which keeps it up to date.")}{canManage && ` ${t("A manager you save here stays until you remove it.")}`}
              </p>
            )}
          </div>
          {canManage ? (
            // Keyed so the form starts from the saved manager after each change.
            <ManagerEditor key={manager?.id ?? ""} personId={id} current={manager} />
          ) : (
            <p className="text-sm">{manager?.displayName ?? t("Not set")}</p>
          )}
        </Card>
      )}
      <Card className="grid gap-3">
        <CardTitle>{t("Groups")}</CardTitle>
        {groups.length === 0 ? (
          <p className="text-sm">{t("None.")}</p>
        ) : (
          <ul className="grid gap-1 text-sm">
            {groups.map((g) => (
              <li key={g.id}>
                <Link to="/groups/$id" params={{ id: g.id }} className="text-primary underline-offset-4 hover:underline">
                  {g.name}
                </Link>
              </li>
            ))}
          </ul>
        )}
      </Card>
      <HeldRoles personId={id} groupIds={groups.map((g) => g.id)} />
    </section>
  );
}
