import { useState } from "react";
import { useAssignmentMembers, useAutomaticAssignment, useChatTeams, useGroups, usePauseAssignment, useSetAutomaticAssignment, useSetChatTeam, type AssignmentMode, type TeamMember } from "@/api/queries";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Select } from "@/components/ui/input";
import { PageTitle } from "@/components/ui/PageTitle";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HelpLink } from "@/help/HelpLink";
import { formatDateTime } from "@/lib/dates";

const modes: readonly { value: AssignmentMode; label: string }[] = [
  { value: "Off", label: "Off: they wait in the queue" },
  { value: "InTurn", label: "In turn" },
  { value: "LeastOpen", label: "To whoever has the fewest open tickets" },
];

function MemberState({ member }: { member: TeamMember }) {
  if (!member.canWork) return <Badge>Can&apos;t work on tickets</Badge>;
  if (member.pause.isPaused) return <Badge tone="warning">{member.pause.until ? `Paused until ${formatDateTime(member.pause.until)}` : "Paused"}</Badge>;
  return <Badge tone="success">Gets tickets</Badge>;
}

function Members({ groupId }: { groupId: string }) {
  const members = useAssignmentMembers(groupId);
  const pause = usePauseAssignment();
  if (members.isPending) return <Loading />;
  if (members.isError) return <ErrorMessage onRetry={() => void members.refetch()}>{members.error.message}</ErrorMessage>;
  if (members.data.length === 0) return <p className="text-sm text-muted-foreground">This team has no members.</p>;
  return (
    <div className="grid gap-2">
      <ul className="grid gap-2 text-sm">
        {members.data.map((m) => (
          <li key={m.personId} className="flex flex-wrap items-center gap-2">
            <span className="font-medium">{m.displayName}</span>
            <MemberState member={m} />
            <span className="text-muted-foreground">{m.openItems} open</span>
            {m.canWork && (
              <Button
                size="sm"
                variant="outline"
                className="ml-auto"
                disabled={pause.isPending}
                aria-label={`${m.pause.isPaused ? "Resume" : "Pause"} ${m.displayName}`}
                onClick={() => pause.mutate({ personId: m.personId, pause: !m.pause.isPaused })}
              >
                {m.pause.isPaused ? "Resume" : "Pause"}
              </Button>
            )}
          </li>
        ))}
      </ul>
      <p className="text-xs text-muted-foreground">
        A pause counts for every team the person is in. Someone who can&apos;t work on tickets needs a role such as Agent, or has to sign in once first.
      </p>
      {pause.error && (
        <p role="alert" className="text-sm text-destructive">
          {pause.error.message}
        </p>
      )}
    </div>
  );
}

/** Which teams' new tickets find an assignee by themselves, and who takes part. */
export function AutomaticAssignmentPage() {
  const groups = useGroups();
  const teams = useAutomaticAssignment();
  const save = useSetAutomaticAssignment();
  const chatTeams = useChatTeams();
  const setChat = useSetChatTeam();
  const [open, setOpen] = useState<string | null>(null);
  const failed = groups.error ?? teams.error ?? chatTeams.error;
  const modeOf = (id: string) => teams.data?.find((t) => t.group.id === id)?.mode ?? "Off";

  return (
    <section className="grid gap-4">
      <div>
        <PageTitle>
          Automatic assignment <HelpLink topic="automaticAssignment" />
        </PageTitle>
        <p className="text-sm text-muted-foreground">
          Gives tickets that reach a team without an assignee to one of its members. People can pause this for themselves in the account menu.
        </p>
      </div>
      {(save.error ?? setChat.error) && (
        <p role="alert" className="text-sm text-destructive">
          {(save.error ?? setChat.error)?.message}
        </p>
      )}
      {failed ? (
        <ErrorMessage onRetry={() => void Promise.all([groups.refetch(), teams.refetch(), chatTeams.refetch()])}>{failed.message}</ErrorMessage>
      ) : !groups.data || !teams.data || !chatTeams.data ? (
        <Loading />
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Team</TableHead>
              <TableHead>New tickets go to members</TableHead>
              <TableHead>
                Live chat <HelpLink topic="liveChat" />
              </TableHead>
              <TableHead>
                <span className="sr-only">Members</span>
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {groups.data.map((g) => (
              <TableRow key={g.id} className="align-top">
                <TableCell className="font-medium">{g.name}</TableCell>
                <TableCell className="grid gap-3">
                  <Select
                    aria-label={`Assign ${g.name}'s tickets`}
                    className="max-w-xs"
                    value={modeOf(g.id)}
                    disabled={save.isPending}
                    onChange={(e) => save.mutate({ groupId: g.id, mode: e.target.value as AssignmentMode })}
                  >
                    {modes.map((m) => (
                      <option key={m.value} value={m.value}>
                        {m.label}
                      </option>
                    ))}
                  </Select>
                  {open === g.id && <Members groupId={g.id} />}
                </TableCell>
                <TableCell>
                  <input
                    type="checkbox"
                    className="size-4"
                    aria-label={`Live chat with ${g.name}`}
                    checked={chatTeams.data.some((t) => t.id === g.id)}
                    disabled={setChat.isPending}
                    onChange={(e) => setChat.mutate({ groupId: g.id, isOn: e.target.checked })}
                  />
                </TableCell>
                <TableCell>
                  <Button size="sm" variant="outline" aria-expanded={open === g.id} aria-label={`Members of ${g.name}`} onClick={() => setOpen(open === g.id ? null : g.id)}>
                    Members
                  </Button>
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
    </section>
  );
}
