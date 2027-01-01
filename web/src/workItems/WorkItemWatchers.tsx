import { Eye, EyeOff, X } from "lucide-react";
import { fieldErrors } from "@/api/problems";
import { useChangeWatcher, useWorkItemWatchers } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Label } from "@/components/ui/label";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { PersonPicker } from "./PersonPicker";
import { useCanReadPeople } from "./useCanReadPeople";
import { t } from "@/i18n/i18n";

/** Lets people follow a work item. The server says who may see and choose the other watchers. */
export function WorkItemWatchers({ workItemId, portal }: { workItemId: string; portal: boolean }) {
  const watchers = useWorkItemWatchers(workItemId);
  const change = useChangeWatcher(workItemId);
  const canReadPeople = useCanReadPeople();
  const watching = watchers.data?.watching ?? false;
  const people = portal ? null : watchers.data?.people;
  const canManage = !portal && (watchers.data?.canManage ?? false);

  return (
    <Card className="grid gap-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 className="font-semibold">{t("Watchers")}</h2>
        {watchers.data && (
          <Button size="sm" variant="outline" disabled={change.isPending} onClick={() => change.mutate({ watch: !watching })}>
            {watching ? <EyeOff aria-hidden="true" /> : <Eye aria-hidden="true" />}
            {watching ? t("Stop watching") : t("Watch")}
          </Button>
        )}
      </div>
      {watchers.isError ? (
        <ErrorMessage onRetry={() => void watchers.refetch()}>{watchers.error.message}</ErrorMessage>
      ) : watchers.isPending ? (
        <Loading />
      ) : (
        <>
          <p className="text-sm text-muted-foreground">
            {watching ? t("You're notified of new notes, files and status changes.") : t("Watch this ticket to be notified of new notes, files and status changes.")}
          </p>
          {people && people.length > 0 && (
            <ul className="grid gap-1">
              {people.map((person) => (
                <li key={person.id} className="flex items-center justify-between gap-2 text-sm">
                  <span className="min-w-0 break-words">{person.displayName}</span>
                  {canManage && (
                    <Button size="sm" variant="ghost" aria-label={t("Remove {name} as a watcher", { name: person.displayName })} disabled={change.isPending} onClick={() => change.mutate({ watch: false, personId: person.id })}>
                      <X aria-hidden="true" />
                    </Button>
                  )}
                </li>
              ))}
            </ul>
          )}
          {canManage && canReadPeople && (
            <div className="grid gap-1.5">
              <Label htmlFor={`watcher-${workItemId}`}>{t("Add someone")}</Label>
              {/* Starts over once someone was added. */}
              <PersonPicker key={people?.length} id={`watcher-${workItemId}`} value={null} onChange={(person) => person && change.mutate({ watch: true, personId: person.id })} />
              {watchers.data.canAddWithoutAccess && (
                <p className="text-xs text-muted-foreground">
                  {t("You can also add people who can't open this ticket. They're sent its title, status changes and public notes.")}
                </p>
              )}
            </div>
          )}
        </>
      )}
      {change.error && <ErrorMessage>{Object.values(fieldErrors(change.error))[0] ?? change.error.message}</ErrorMessage>}
    </Card>
  );
}

/** For a ticket that can't be opened: lets someone who was made a watcher of it stop. Shows nothing to anyone else. */
export function WatchingWithoutAccess({ workItemId }: { workItemId: string }) {
  const watchers = useWorkItemWatchers(workItemId);
  const change = useChangeWatcher(workItemId);
  if (change.isSuccess) return <p role="status">{t("You no longer watch this ticket.")}</p>;
  if (!watchers.data?.watching) return null;

  return (
    <Card className="grid justify-items-start gap-3">
      <p>{t("You watch this ticket but can't open it. You may be sent its status changes and public notes.")}</p>
      <Button size="sm" variant="outline" disabled={change.isPending} onClick={() => change.mutate({ watch: false })}>
        <EyeOff aria-hidden="true" />
        {t("Stop watching")}
      </Button>
      {change.error && <ErrorMessage>{change.error.message}</ErrorMessage>}
    </Card>
  );
}
