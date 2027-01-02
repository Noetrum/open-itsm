import { FormActions } from "@/forms/FormActions";
import { FormAlert } from "@/forms/FormAlert";
import { Link } from "@tanstack/react-router";
import { Building2 } from "lucide-react";
import { useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useDeleteSupplier, useMe, useSaveSupplier, useSuppliers, type Supplier } from "@/api/queries";
import { canManageContracts } from "@/cmdb/agreementModel";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { confirmAction } from "@/components/ui/confirm";
import { Input, Textarea } from "@/components/ui/input";
import { PageHeader } from "@/components/ui/PageHeader";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { FormRow } from "@/forms/FormRow";
import { invalidProps } from "@/forms/invalidProps";
import { useUnsavedWarning } from "@/forms/useUnsavedWarning";
import { t } from "@/i18n/i18n";

function SupplierForm({ start, onDone }: { start?: Supplier; onDone: () => void }) {
  const save = useSaveSupplier();
  // The version shown when the form opened: a refetch mustn't pair these values with a newer one.
  const [existing] = useState(start && { id: start.id, version: start.version });
  const [name, setName] = useState(start?.name ?? "");
  const [contact, setContact] = useState(start?.contact ?? "");
  const [notes, setNotes] = useState(start?.notes ?? "");
  const [dirty, setDirty] = useState(false);
  useUnsavedWarning(dirty);
  const errors = fieldErrors(save.error);
  const problem =
    save.error instanceof ApiError && save.error.status === 412
      ? t("Someone else changed this supplier. Reload the page to see their change, then save again.")
      : save.error && Object.keys(errors).length === 0
        ? save.error.message
        : undefined;
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    save.mutate({ request: { name, contact: contact.trim() || null, notes: notes.trim() || null }, ...(existing && { existing }) }, { onSuccess: onDone });
  };
  return (
    <Card>
      <form noValidate aria-label={t("Supplier")} className="grid gap-4" onSubmit={submit} onChange={() => setDirty(true)}>
        <CardTitle>{start ? t("Edit {name}", { name: start.name }) : t("New supplier")}</CardTitle>
        <FormRow id="supplier-name" label={t("Name")} required message={errors.name}>
          <Input id="supplier-name" value={name} maxLength={200} onChange={(e) => setName(e.target.value)} {...invalidProps("supplier-name", errors.name)} />
        </FormRow>
        <FormRow id="supplier-contact" label={t("How to reach them")} message={errors.contact}>
          <Textarea id="supplier-contact" rows={3} placeholder={t("Support number, customer portal, account manager")} value={contact} maxLength={1000} onChange={(e) => setContact(e.target.value)} {...invalidProps("supplier-contact", errors.contact)} />
        </FormRow>
        <FormRow id="supplier-notes" label={t("Notes")} message={errors.notes}>
          <Textarea id="supplier-notes" rows={2} value={notes} maxLength={2000} onChange={(e) => setNotes(e.target.value)} {...invalidProps("supplier-notes", errors.notes)} />
        </FormRow>
        {problem && (
          <FormAlert>
            {problem}
          </FormAlert>
        )}
        <FormActions>
          <Button type="submit" disabled={save.isPending}>
            {save.isPending ? t("Saving…") : t("Save supplier")}
          </Button>
          <Button variant="outline" disabled={save.isPending} onClick={onDone}>
            {t("Cancel")}
          </Button>
        </FormActions>
      </form>
    </Card>
  );
}

export function SuppliersPage() {
  const suppliers = useSuppliers();
  const remove = useDeleteSupplier();
  const canManage = canManageContracts(useMe().data);
  const [editing, setEditing] = useState<Supplier | "new" | null>(null);
  const askToDelete = async (s: Supplier) => {
    if (await confirmAction({ title: t("Delete “{name}”?", { name: s.name }), description: t("There are no contracts or orders with this supplier."), action: t("Delete supplier") })) remove.mutate({ id: s.id, version: s.version });
  };
  return (
    <section className="grid gap-4">
      <PageHeader
        back={
          <Link to="/cmdb/contracts" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
            ← {t("Contracts and orders")}
          </Link>
        }
        title={t("Suppliers")}
        actions={canManage && editing === null && <Button onClick={() => setEditing("new")}>{t("New supplier")}</Button>}
      />
      {editing !== null && <SupplierForm key={editing === "new" ? "new" : editing.id} {...(editing !== "new" && { start: editing })} onDone={() => setEditing(null)} />}
      {remove.error && <ErrorMessage>{remove.error.message}</ErrorMessage>}
      {suppliers.isPending ? (
        <Loading />
      ) : suppliers.isError ? (
        <ErrorMessage onRetry={() => void suppliers.refetch()}>{suppliers.error.message}</ErrorMessage>
      ) : suppliers.data.length === 0 ? (
        <EmptyState icon={Building2}>{t("No suppliers yet.")}</EmptyState>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>{t("Name")}</TableHead>
              <TableHead>{t("How to reach them")}</TableHead>
              <TableHead>{t("Contracts and orders")}</TableHead>
              {canManage && (
                <TableHead>
                  <span className="sr-only">{t("Actions")}</span>
                </TableHead>
              )}
            </TableRow>
          </TableHeader>
          <TableBody>
            {suppliers.data.map((s) => (
              <TableRow key={s.id}>
                <TableCell>
                  <span className="font-medium">{s.name}</span>
                  {s.notes && <span className="block text-xs whitespace-pre-wrap text-muted-foreground">{s.notes}</span>}
                </TableCell>
                <TableCell className="whitespace-pre-wrap">{s.contact ?? "—"}</TableCell>
                <TableCell>
                  {s.agreements === 0 ? (
                    0
                  ) : (
                    <Link to="/cmdb/contracts" search={{ supplier: s.id }} aria-label={t("Contracts and orders with {name}", { name: s.name })} className="text-primary underline-offset-4 hover:underline">
                      {s.agreements}
                    </Link>
                  )}
                </TableCell>
                {canManage && (
                  <TableCell>
                    <Button size="sm" variant="ghost" aria-label={t("Edit {name}", { name: s.name })} disabled={editing !== null} onClick={() => setEditing(s)}>
                      {t("Edit")}
                    </Button>
                    {s.agreements === 0 && (
                      <Button size="sm" variant="ghost" aria-label={t("Delete {name}", { name: s.name })} disabled={remove.isPending} onClick={() => void askToDelete(s)}>
                        {t("Delete")}
                      </Button>
                    )}
                  </TableCell>
                )}
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
    </section>
  );
}
