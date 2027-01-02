import { FieldError } from "@/forms/FieldError";
import { invalidProps } from "@/forms/invalidProps";
import { Link, useNavigate } from "@tanstack/react-router";
import { useState } from "react";
import { fieldErrors } from "@/api/problems";
import { useAddAllowedOrigin, useAllowedOrigins, useCreateIntegrationClient, useIntegrationClients, useRemoveAllowedOrigin } from "@/api/integrations";
import { Badge } from "@/components/ui/badge";
import { Button, buttonVariants } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HelpLink } from "@/help/HelpLink";
import { PageTitle } from "@/components/ui/PageTitle";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { Blocks } from "lucide-react";
import { t } from "@/i18n/i18n";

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
          <Label htmlFor="client-id">{t("Client id")}</Label>
          <Input id="client-id" {...invalidProps("client-id", errors.clientId)} value={clientId} required onChange={(e) => setClientId(e.target.value)} />
          <p className="text-xs text-muted-foreground">{t("The OAuth client id it signs in with, or a name of your choice if it will only use API keys.")}</p>
          <FieldError id="client-id" {...invalidProps("client-id", errors.clientId)} message={errors.clientId} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="client-name">{t("Name")}</Label>
          <Input id="client-name" {...invalidProps("client-name", errors.name)} value={name} required maxLength={100} onChange={(e) => setName(e.target.value)} />
          <FieldError id="client-name" {...invalidProps("client-name", errors.name)} message={errors.name} />
        </div>
        {create.isError && Object.keys(errors).length === 0 && (
          <p role="alert" className="text-sm text-destructive sm:col-span-2">
            {create.error.message}
          </p>
        )}
        <div className="flex gap-2 sm:col-span-2">
          <Button type="submit" disabled={create.isPending}>
            {create.isPending ? t("Registering…") : t("Register")}
          </Button>
          <Button type="button" variant="ghost" onClick={onClose}>
            {t("Cancel")}
          </Button>
        </div>
      </form>
    </Card>
  );
}

/** Websites allowed to call the API from a browser (CORS). */
function OriginsCard() {
  const origins = useAllowedOrigins();
  const add = useAddAllowedOrigin();
  const remove = useRemoveAllowedOrigin();
  const [origin, setOrigin] = useState("");
  const [description, setDescription] = useState("");
  const errors = fieldErrors(add.error);
  const failure = add.error && Object.keys(errors).length === 0 ? add.error.message : (remove.error?.message ?? null);

  return (
    <Card className="grid gap-3">
      <CardTitle>{t("Allowed websites")}</CardTitle>
      <p className="text-sm text-muted-foreground">
        {t("Other websites that may call the API from a browser. Callers still need a token and permissions; this web app never needs an entry.")}
      </p>
      {origins.isPending ? (
        <Loading />
      ) : origins.isError ? (
        <ErrorMessage onRetry={() => void origins.refetch()}>{origins.error.message}</ErrorMessage>
      ) : origins.data.length === 0 ? (
        <p className="text-sm">{t("None.")}</p>
      ) : (
        <ul className="grid gap-1">
          {origins.data.map((o) => (
            <li key={o.id} className="flex items-center gap-3 text-sm">
              <code>{o.origin}</code>
              <span className="text-muted-foreground">{o.description}</span>
              <Button size="sm" variant="ghost" className="ml-auto" disabled={remove.isPending} onClick={() => remove.mutate(o.id)}>
                {t("Remove")}
              </Button>
            </li>
          ))}
        </ul>
      )}
      <form
        className="flex flex-wrap items-end gap-2"
        onSubmit={(e) => {
          e.preventDefault();
          add.mutate(
            { origin: origin.trim(), description: description.trim() },
            {
              onSuccess: () => {
                setOrigin("");
                setDescription("");
              },
            },
          );
        }}
      >
        <div className="grid gap-1.5">
          <Label htmlFor="origin">{t("Origin")}</Label>
          <Input id="origin" {...invalidProps("origin", errors.origin)} value={origin} required placeholder="https://portal.example.com" onChange={(e) => setOrigin(e.target.value)} />
          <FieldError id="origin" {...invalidProps("origin", errors.origin)} message={errors.origin} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="origin-description">{t("Description")}</Label>
          <Input id="origin-description" value={description} required onChange={(e) => setDescription(e.target.value)} />
        </div>
        <Button type="submit" variant="outline" disabled={add.isPending}>
          {t("Allow")}
        </Button>
      </form>
      {failure && (
        <p role="alert" className="text-sm text-destructive">
          {failure}
        </p>
      )}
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
          <PageTitle>{t("Integrations")} <HelpLink topic="integrations" /></PageTitle>
          <p className="text-sm text-muted-foreground">
            {t("Systems that call the API. Each starts with no permissions and no allowed networks, so it can do nothing until you grant both.")}
          </p>
        </div>
        <div className="flex gap-2">
          <Link to="/integrations/webhooks" className={buttonVariants({ variant: "outline" })}>
            {t("Webhooks")}
          </Link>
          {!adding && <Button onClick={() => setAdding(true)}>{t("Register a client")}</Button>}
        </div>
      </div>

      {adding && <NewClientForm onClose={() => setAdding(false)} />}

      {clients.isPending ? (
        <Loading />
      ) : clients.isError ? (
        <ErrorMessage onRetry={() => void clients.refetch()}>{clients.error.message}</ErrorMessage>
      ) : clients.data.length === 0 ? (
        <EmptyState icon={Blocks}>{t("No clients are registered.")}</EmptyState>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>{t("Client")}</TableHead>
              <TableHead>{t("Status")}</TableHead>
              <TableHead>{t("Permissions")}</TableHead>
              <TableHead>{t("Active keys")}</TableHead>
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
                <TableCell>{c.isEnabled ? <Badge tone="success">{t("Enabled")}</Badge> : <Badge>{t("Disabled")}</Badge>}</TableCell>
                <TableCell className="text-xs">{c.permissions.length === 0 ? <span className="text-muted-foreground">{t("None")}</span> : c.permissions.join(", ")}</TableCell>
                <TableCell>{c.activeApiKeys}</TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}

      <OriginsCard />
    </section>
  );
}
