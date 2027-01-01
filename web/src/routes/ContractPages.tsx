import { FormActions } from "@/forms/FormActions";
import { FormAlert } from "@/forms/FormAlert";
import { FormSection } from "@/forms/FormSection";
import { Link, useNavigate } from "@tanstack/react-router";
import { Banknote, CalendarDays, FileText, Server } from "lucide-react";
import { useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useAgreement, useAgreements, useDeleteAgreement, useMe, useSaveAgreement, useSuppliers, type Agreement } from "@/api/queries";
import { AgreementTable } from "@/cmdb/AgreementTable";
import { canManageContracts, formatAmount, kinds, statuses, statusLabel } from "@/cmdb/agreementModel";
import { CiPicker } from "@/cmdb/CiPicker";
import { Button, buttonVariants } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { confirmAction } from "@/components/ui/confirm";
import { Input, Select, Textarea } from "@/components/ui/input";
import { PageHeader } from "@/components/ui/PageHeader";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { FormRow } from "@/forms/FormRow";
import { invalidProps } from "@/forms/invalidProps";
import { useUnsavedWarning } from "@/forms/useUnsavedWarning";
import { HelpLink } from "@/help/HelpLink";
import { formatDay } from "@/lib/dates";
import { SearchBox } from "@/workItems/SearchBox";

const backClass = "text-sm text-muted-foreground underline-offset-4 hover:underline";
const back = (
  <Link to="/cmdb/contracts" className={backClass}>
    ← Contracts and orders
  </Link>
);

export function ContractsPage() {
  const [q, setQ] = useState("");
  const [kind, setKind] = useState<Agreement["kind"] | "">("");
  const agreements = useAgreements({ q, kind: kind || undefined });
  const canManage = canManageContracts(useMe().data);
  return (
    <section className="grid gap-4">
      <PageHeader
        back={
          <Link to="/cmdb" className={backClass}>
            ← Configuration items
          </Link>
        }
        title={
          <>
            Contracts and orders <HelpLink topic="contracts" />
          </>
        }
        description="What was agreed with suppliers, and the configuration items it's for."
        actions={
          <>
            <Link to="/cmdb/suppliers" className={buttonVariants({ variant: "outline" })}>
              Suppliers
            </Link>
            {canManage && (
              <Link to="/cmdb/contracts/new" className={buttonVariants()}>
                New contract or order
              </Link>
            )}
          </>
        }
      />
      <div className="flex flex-wrap items-end gap-3">
        <SearchBox id="contract-search" initial="" onSearch={setQ} placeholder="Name, number or supplier" />
        <Select aria-label="Kind" className="w-fit" value={kind} onChange={(e) => setKind(e.target.value as Agreement["kind"] | "")}>
          <option value="">Contracts and orders</option>
          {kinds.map((k) => (
            <option key={k.key} value={k.key}>
              {k.label}s only
            </option>
          ))}
        </Select>
      </div>
      {agreements.isPending ? (
        <Loading />
      ) : agreements.isError ? (
        <ErrorMessage onRetry={() => void agreements.refetch()}>{agreements.error.message}</ErrorMessage>
      ) : agreements.data.items.length === 0 ? (
        <EmptyState icon={FileText}>{q || kind ? "Nothing matches." : "No contracts or orders recorded yet."}</EmptyState>
      ) : (
        <>
          <AgreementTable agreements={agreements.data.items} />
          {agreements.data.isTruncated && <p className="text-sm text-muted-foreground">These are the first 200. Search to find the others.</p>}
        </>
      )}
    </section>
  );
}

type Form = {
  kind: Agreement["kind"];
  name: string;
  supplierId: string;
  status: Agreement["status"];
  reference: string;
  startsOn: string;
  endsOn: string;
  noticeDays: string;
  amount: string;
  currency: string;
  per: NonNullable<Agreement["amount"]>["per"];
  notes: string;
};

const toForm = (a: Agreement | undefined): Form => ({
  kind: a?.kind ?? "Contract",
  name: a?.name ?? "",
  supplierId: a?.supplier.id ?? "",
  status: a?.status ?? "Open",
  reference: a?.reference ?? "",
  startsOn: a?.startsOn ?? "",
  endsOn: a?.endsOn ?? "",
  noticeDays: a?.noticeDays?.toString() ?? "",
  amount: a?.amount?.value.toString() ?? "",
  currency: a?.amount?.currency ?? "",
  per: a?.amount?.per ?? "Once",
  notes: a?.notes ?? "",
});

const emptyId = "00000000-0000-0000-0000-000000000000";

function Editor({ start, onDone }: { start?: Agreement; onDone: () => void }) {
  const navigate = useNavigate();
  const save = useSaveAgreement();
  const suppliers = useSuppliers();
  // The version shown when the form opened: a refetch mustn't pair these values with a newer one.
  const [existing] = useState(start && { id: start.id, version: start.version });
  const [form, setForm] = useState(() => toForm(start));
  const [items, setItems] = useState<readonly { id: string; name: string }[]>(start?.items ?? []);
  const [dirty, setDirty] = useState(false);
  useUnsavedWarning(dirty);
  const set = (part: Partial<Form>) => {
    setForm((f) => ({ ...f, ...part }));
    setDirty(true);
  };
  const changeItems = (next: typeof items) => {
    setItems(next);
    setDirty(true);
  };

  const errors = fieldErrors(save.error);
  const problem =
    save.error instanceof ApiError && save.error.status === 412
      ? "Someone else changed this. Reload the page to see their change, then save again."
      : save.error && Object.keys(errors).length === 0
        ? save.error.message
        : undefined;
  const isContract = form.kind === "Contract";

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    save.mutate(
      {
        request: {
          kind: form.kind,
          name: form.name,
          supplierId: form.supplierId || emptyId,
          status: form.status,
          reference: form.reference.trim() || null,
          startsOn: form.startsOn || null,
          endsOn: form.endsOn || null,
          noticeDays: isContract && form.noticeDays !== "" ? Number(form.noticeDays) : null,
          amount: form.amount === "" ? null : { value: Number(form.amount), currency: form.currency.trim().toUpperCase(), per: form.per },
          notes: form.notes.trim() || null,
          items: items.map((i) => i.id),
        },
        ...(existing && { existing }),
      },
      {
        onSuccess: (saved) => {
          setDirty(false);
          if (existing) onDone();
          else void navigate({ to: "/cmdb/contracts/$id", params: { id: saved.id }, ignoreBlocker: true });
        },
      },
    );
  };

  return (
    <section className="mx-auto grid w-full max-w-3xl gap-4">
      <PageHeader back={back} title={start ? `Edit ${start.name}` : "New contract or order"} />
      <Card className="grid gap-4">
        <form id="agreement-form" noValidate aria-label="Contract or order" className="grid gap-4" onSubmit={submit}>
          <FormSection title="Basics" icon={FileText}>
            <div className="grid gap-4 sm:grid-cols-2">
              <FormRow id="agreement-kind" label="Kind" message={errors.kind}>
                <Select id="agreement-kind" disabled={existing !== undefined} value={form.kind} onChange={(e) => set({ kind: e.target.value as Form["kind"] })}>
                  {kinds.map((k) => (
                    <option key={k.key} value={k.key}>
                      {k.label}
                    </option>
                  ))}
                </Select>
              </FormRow>
              <FormRow id="agreement-status" label="Status" message={errors.status}>
                <Select id="agreement-status" value={form.status} onChange={(e) => set({ status: e.target.value as Form["status"] })}>
                  {statuses.map((s) => (
                    <option key={s} value={s}>
                      {statusLabel(form.kind, s)}
                    </option>
                  ))}
                </Select>
              </FormRow>
              <FormRow id="agreement-name" label="Name" required message={errors.name}>
                <Input id="agreement-name" value={form.name} maxLength={200} onChange={(e) => set({ name: e.target.value })} {...invalidProps("agreement-name", errors.name)} />
              </FormRow>
              <FormRow id="agreement-supplier" label="Supplier" required message={errors.supplierId}>
                <Select id="agreement-supplier" value={form.supplierId} onChange={(e) => set({ supplierId: e.target.value })} {...invalidProps("agreement-supplier", errors.supplierId)}>
                  <option value="">Choose…</option>
                  {suppliers.data?.map((s) => (
                    <option key={s.id} value={s.id}>
                      {s.name}
                    </option>
                  ))}
                </Select>
              </FormRow>
              <div className="sm:col-span-2">
                <FormRow id="agreement-notes" label="Notes" message={errors.notes}>
                  <Textarea id="agreement-notes" rows={3} value={form.notes} maxLength={4000} onChange={(e) => set({ notes: e.target.value })} {...invalidProps("agreement-notes", errors.notes)} />
                </FormRow>
              </div>
            </div>
            {suppliers.data?.length === 0 && (
              <p className="text-sm text-muted-foreground">
                There are no suppliers yet.{" "}
                <Link to="/cmdb/suppliers" className="text-primary underline-offset-4 hover:underline">
                  Add one first
                </Link>
                .
              </p>
            )}
            {suppliers.isError && <ErrorMessage onRetry={() => void suppliers.refetch()}>{suppliers.error.message}</ErrorMessage>}
          </FormSection>
          <FormSection title="Terms" icon={CalendarDays} className="sm:grid-cols-2">
            <FormRow id="agreement-reference" label="Number" message={errors.reference}>
              <Input id="agreement-reference" value={form.reference} maxLength={200} onChange={(e) => set({ reference: e.target.value })} {...invalidProps("agreement-reference", errors.reference)} />
            </FormRow>
            {isContract && (
              <FormRow id="agreement-notice" label="Notice period in days" message={errors.noticeDays}>
                <Input id="agreement-notice" type="number" min={0} value={form.noticeDays} onChange={(e) => set({ noticeDays: e.target.value })} {...invalidProps("agreement-notice", errors.noticeDays)} />
              </FormRow>
            )}
            <FormRow id="agreement-start" label={isContract ? "First day" : "Ordered on"} message={errors.startsOn}>
              <Input id="agreement-start" type="date" value={form.startsOn} onChange={(e) => set({ startsOn: e.target.value })} />
            </FormRow>
            <FormRow id="agreement-end" label={isContract ? "Last day" : "Expected on"} message={errors.endsOn}>
              <Input id="agreement-end" type="date" value={form.endsOn} onChange={(e) => set({ endsOn: e.target.value })} {...invalidProps("agreement-end", errors.endsOn)} />
            </FormRow>
          </FormSection>
          <FormSection title="Cost" icon={Banknote} className="sm:grid-cols-3">
            <FormRow id="agreement-amount" label="Amount" message={errors["amount.value"]}>
              <Input id="agreement-amount" type="number" min={0} step="0.01" value={form.amount} onChange={(e) => set({ amount: e.target.value })} {...invalidProps("agreement-amount", errors["amount.value"])} />
            </FormRow>
            <FormRow id="agreement-currency" label="Currency" message={errors["amount.currency"]}>
              <Input id="agreement-currency" placeholder="EUR" maxLength={3} value={form.currency} onChange={(e) => set({ currency: e.target.value })} {...invalidProps("agreement-currency", errors["amount.currency"])} />
            </FormRow>
            <FormRow id="agreement-per" label="Paid" message={errors["amount.per"]}>
              <Select id="agreement-per" value={form.per} onChange={(e) => set({ per: e.target.value as Form["per"] })}>
                <option value="Once">Once</option>
                <option value="Month">Every month</option>
                <option value="Year">Every year</option>
              </Select>
            </FormRow>
          </FormSection>
        </form>
        {/* Outside the form: the picker has a search form of its own. */}
        <FormSection title="Configuration items it's for" icon={Server}>
          {items.length > 0 && (
            <ul className="grid gap-1">
              {items.map((i) => (
                <li key={i.id} className="flex items-center justify-between gap-2 text-sm">
                  {i.name}
                  <Button size="sm" variant="ghost" aria-label={`Remove ${i.name}`} onClick={() => changeItems(items.filter((x) => x !== i))}>
                    Remove
                  </Button>
                </li>
              ))}
            </ul>
          )}
          <CiPicker id="agreement-item" busy={false} exclude={items.map((i) => i.id)} onPick={(item) => changeItems([...items, { id: item.id, name: item.name }])} />
          {errors.items && (
            <p role="alert" className="text-sm text-destructive">
              {errors.items}
            </p>
          )}
        </FormSection>
        {problem && (
          <FormAlert>
            {problem}
          </FormAlert>
        )}
        <FormActions>
          <Button type="submit" form="agreement-form" disabled={save.isPending}>
            {save.isPending ? "Saving…" : "Save"}
          </Button>
          <Button variant="outline" disabled={save.isPending} onClick={onDone}>
            Cancel
          </Button>
        </FormActions>
      </Card>
    </section>
  );
}

export function NewContractPage() {
  const navigate = useNavigate();
  return <Editor onDone={() => void navigate({ to: "/cmdb/contracts" })} />;
}

export function ContractPage({ id }: { id: string }) {
  const navigate = useNavigate();
  const agreement = useAgreement(id);
  const remove = useDeleteAgreement();
  const canManage = canManageContracts(useMe().data);
  const [editing, setEditing] = useState(false);
  if (agreement.isPending) return <Loading />;
  if (agreement.isError) return <ErrorMessage onRetry={() => void agreement.refetch()}>{agreement.error.message}</ErrorMessage>;
  const a = agreement.data;
  if (editing) return <Editor start={a} onDone={() => setEditing(false)} />;
  const askToDelete = async () => {
    if (!(await confirmAction({ title: `Delete “${a.name}”?`, description: "To keep it as a record, set its status instead.", action: "Delete" }))) return;
    remove.mutate({ id: a.id, version: a.version }, { onSuccess: () => void navigate({ to: "/cmdb/contracts" }) });
  };
  const isContract = a.kind === "Contract";
  const facts: [string, string][] = [
    ["Supplier", a.supplier.name],
    ["Status", statusLabel(a.kind, a.status)],
    ["Number", a.reference ?? "—"],
    [isContract ? "First day" : "Ordered on", a.startsOn ? formatDay(a.startsOn) : "—"],
    [isContract ? "Last day" : "Expected on", a.endsOn ? formatDay(a.endsOn) : "—"],
    ...(isContract ? [["Give notice by", a.noticeBy ? formatDay(a.noticeBy) : "—"] as [string, string]] : []),
    ["Amount", formatAmount(a.amount)],
  ];
  return (
    <section className="grid gap-4">
      <PageHeader
        back={back}
        title={a.name}
        description={a.kind}
        actions={
          canManage && (
            <>
              <Button variant="outline" onClick={() => setEditing(true)}>
                Edit
              </Button>
              <Button variant="destructive-outline" disabled={remove.isPending} onClick={() => void askToDelete()}>
                Delete
              </Button>
            </>
          )
        }
      />
      {remove.error && <ErrorMessage>{remove.error.message}</ErrorMessage>}
      <div className="grid items-start gap-4 lg:grid-cols-2">
        <Card>
          <dl className="grid grid-cols-[auto_1fr] gap-x-6 gap-y-2 text-sm">
            {facts.map(([label, value]) => (
              <div key={label} className="contents">
                <dt className="text-muted-foreground">{label}</dt>
                <dd>{value}</dd>
              </div>
            ))}
          </dl>
        </Card>
        <Card className="grid gap-3">
          <h2 className="font-semibold">Configuration items</h2>
          {a.items.length === 0 ? (
            <p className="text-sm text-muted-foreground">None linked.</p>
          ) : (
            <ul className="grid gap-1 text-sm">
              {a.items.map((i) => (
                <li key={i.id}>
                  <Link to="/cmdb/$id" params={{ id: i.id }} className="text-primary underline-offset-4 hover:underline">
                    {i.name}
                  </Link>
                </li>
              ))}
            </ul>
          )}
        </Card>
      </div>
      {a.notes && (
        <Card className="grid gap-2">
          <h2 className="font-semibold">Notes</h2>
          <p className="text-sm whitespace-pre-wrap">{a.notes}</p>
        </Card>
      )}
    </section>
  );
}
