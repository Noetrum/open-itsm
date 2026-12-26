import { Link, useNavigate } from "@tanstack/react-router";
import { useState } from "react";
import { fieldErrors } from "@/api/problems";
import { useCreateIntegrationClient, useIntegrationClients } from "@/api/integrations";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";

function NewClientForm({ onClose }: { onClose: () => void }) {
  const create = useCreateIntegrationClient();
  const navigate = useNavigate();
  const [clientId, setClientId] = useState("");
  const [name, setName] = useState("");
  const errors = fieldErrors(create.error);

  return (
    <Card>
      <form
        className="grid gap-3 sm:grid-cols-2"
        onSubmit={(e) => {
          e.preventDefault();
          create.mutate(
            { clientId: clientId.trim(), name: name.trim() },
            { onSuccess: (client) => void navigate({ to: "/integrations/clients/$clientId", params: { clientId: client.clientId } }) },
          );
        }}
      >
        <div className="grid gap-1.5">
          <Label htmlFor="client-id">Client id</Label>
          <Input id="client-id" value={clientId} required onChange={(e) => setClientId(e.target.value)} />
          <p className="text-xs text-muted-foreground">The OAuth client id it signs in with, or a name of your choice if it will only use API keys.</p>
          {errors.clientId && <p className="text-xs text-destructive">{errors.clientId}</p>}
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="client-name">Name</Label>
          <Input id="client-name" value={name} required maxLength={100} onChange={(e) => setName(e.target.value)} />
          {errors.name && <p className="text-xs text-destructive">{errors.name}</p>}
        </div>
        {create.isError && Object.keys(errors).length === 0 && (
          <p role="alert" className="text-sm text-destructive sm:col-span-2">
            {create.error.message}
          </p>
        )}
        <div className="flex gap-2 sm:col-span-2">
          <Button type="submit" disabled={create.isPending}>
            {create.isPending ? "Registering…" : "Register"}
          </Button>
          <Button type="button" variant="ghost" onClick={onClose}>
            Cancel
          </Button>
        </div>
      </form>
    </Card>
  );
}

/** Integration clients: the systems allowed to call the API, each with its own permissions, keys and networks. */
export function IntegrationsPage() {
  const clients = useIntegrationClients();
  const [adding, setAdding] = useState(false);

  return (
    <section className="grid gap-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h1 className="text-xl font-semibold">Integrations</h1>
          <p className="text-sm text-muted-foreground">
            Systems that call the API. Each starts with no permissions and no allowed networks, so it can do nothing until you grant both.
          </p>
        </div>
        <div className="flex gap-2">
          <Link to="/integrations/webhooks" className="inline-flex h-9 items-center rounded-md border border-border px-4 text-sm font-medium hover:bg-muted">
            Webhooks
          </Link>
          {!adding && <Button onClick={() => setAdding(true)}>Register a client</Button>}
        </div>
      </div>

      {adding && <NewClientForm onClose={() => setAdding(false)} />}

      {clients.isPending ? (
        <p className="text-sm text-muted-foreground">Loading…</p>
      ) : clients.isError ? (
        <p role="alert" className="text-sm text-destructive">
          {clients.error.message}
        </p>
      ) : clients.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">No clients are registered.</p>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Client</TableHead>
              <TableHead>Status</TableHead>
              <TableHead>Permissions</TableHead>
              <TableHead>Active keys</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {clients.data.map((c) => (
              <TableRow key={c.clientId}>
                <TableCell>
                  <Link to="/integrations/clients/$clientId" params={{ clientId: c.clientId }} className="font-medium text-primary underline-offset-4 hover:underline">
                    {c.name}
                  </Link>
                  <code className="block text-xs text-muted-foreground">{c.clientId}</code>
                </TableCell>
                <TableCell>{c.isEnabled ? <Badge tone="success">Enabled</Badge> : <Badge>Disabled</Badge>}</TableCell>
                <TableCell className="text-xs">{c.permissions.length === 0 ? <span className="text-muted-foreground">None</span> : c.permissions.join(", ")}</TableCell>
                <TableCell>{c.activeApiKeys}</TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
    </section>
  );
}
