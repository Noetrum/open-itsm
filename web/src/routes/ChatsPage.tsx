import { Link } from "@tanstack/react-router";
import { MessagesSquare } from "lucide-react";
import { useMyChats } from "@/api/queries";
import { ChatAvailability } from "@/chat/ChatAvailability";
import { Badge } from "@/components/ui/badge";
import { PageHeader } from "@/components/ui/PageHeader";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HelpLink } from "@/help/HelpLink";
import { RelativeTime } from "@/lib/RelativeTime";

/** The chats someone is answering, and those waiting that they can answer. */
export function ChatsPage() {
  const chats = useMyChats();
  return (
    <section className="grid gap-4">
      <PageHeader
        title={
          <>
            Chats <HelpLink topic="liveChat" />
          </>
        }
        description="Requesters who want to talk about their ticket now. Open one to answer it."
        actions={<ChatAvailability />}
      />
      {chats.isPending ? (
        <Loading />
      ) : chats.isError ? (
        <ErrorMessage onRetry={() => void chats.refetch()}>{chats.error.message}</ErrorMessage>
      ) : !chats.data.isEnabled ? (
        <EmptyState icon={MessagesSquare}>Live chat is off.</EmptyState>
      ) : chats.data.items.length === 0 ? (
        <EmptyState icon={MessagesSquare}>{chats.data.availableUntil ? "Nobody is waiting." : "Nobody is waiting. Requesters can start a chat once someone is available."}</EmptyState>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Ticket</TableHead>
              <TableHead>Requester</TableHead>
              <TableHead>State</TableHead>
              <TableHead>Waiting since</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {chats.data.items.map((c) => (
              <TableRow key={c.workItemId}>
                <TableCell>
                  <Link to="/work-items/$id" params={{ id: c.workItemId }} className="text-primary underline-offset-4 hover:underline">
                    <span className="font-mono">{c.number}</span> {c.title}
                  </Link>
                </TableCell>
                <TableCell>{c.requesterName}</TableCell>
                <TableCell>
                  {c.status === "Waiting" ? <Badge tone="warning">Waiting</Badge> : <Badge tone="success">You&apos;re answering</Badge>} {c.status === "Active" && c.hasUnseen && <Badge tone="info">New messages</Badge>}
                </TableCell>
                <TableCell>{c.status === "Waiting" && <RelativeTime iso={c.waitingSince} />}</TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
    </section>
  );
}
