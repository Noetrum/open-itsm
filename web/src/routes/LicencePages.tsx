import { FormActions } from "@/forms/FormActions";
import { FormAlert } from "@/forms/FormAlert";
import { FormSection } from "@/forms/FormSection";
import { Link, useNavigate } from "@tanstack/react-router";
import { FileBadge, FileText, Package, Receipt } from "lucide-react";
import { useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useDeleteLicence, useLicence, useLicences, useMe, useSaveLicence, useSoftwareList, type Licence, type LicencePurchase } from "@/api/queries";
import { canManageLicences, ownedLabel, summarizeLicence } from "@/cmdb/licenceModel";
import { Badge } from "@/components/ui/badge";
import { Button, buttonVariants } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { confirmAction } from "@/components/ui/confirm";
import { Input, Textarea } from "@/components/ui/input";
import { PageHeader } from "@/components/ui/PageHeader";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { FormRow } from "@/forms/FormRow";
import { invalidProps } from "@/forms/invalidProps";
import { useUnsavedWarning } from "@/forms/useUnsavedWarning";
import { HelpLink } from "@/help/HelpLink";
import { formatDay } from "@/lib/dates";
import { useSettled } from "@/lib/useSettled";
import { SearchBox } from "@/workItems/SearchBox";
import { locale, plural, t } from "@/i18n/i18n";

const backClass = "text-sm text-muted-foreground underline-offset-4 hover:underline";
const linkClass = "font-medium text-primary underline-offset-4 hover:underline";
const maxPurchases = 50;

const back = (
  <Link to="/cmdb/licences" className={backClass}>
    ← {t("Licences")}
  </Link>
);

function Standing({ licence }: { licence: Pick<Licence, "owned" | "used" | "shortfall"> }) {
  const { tone, label } = summarizeLicence(licence);
  return <Badge tone={tone}>{label}</Badge>;
}

/** What's owned compared with what's installed. */
export function LicencesPage() {
  const licences = useLicences();
  const canManage = canManageLicences(useMe().data);
  const [q, setQ] = useState("");
  const shown = licences.data?.filter((l) => l.name.toLowerCase().includes(q.trim().toLowerCase())) ?? [];
  const short = licences.data?.filter((l) => l.shortfall > 0).length ?? 0;
  return (
    <section className="grid gap-4">
      <PageHeader
        back={
          <Link to="/cmdb" className={backClass}>
            ← {t("Configuration items")}
          </Link>
        }
        title={
          <>
            {t("Software licences")} <HelpLink topic="licences" />
          </>
        }
        description={t("What was bought, compared with the devices that have the software.")}
        actions={
          canManage && (
            <Link to="/cmdb/licences/new" className={buttonVariants()}>
              {t("New licence")}
            </Link>
          )
        }
      />
      <SearchBox id="licence-search" initial="" onSearch={setQ} placeholder={t("Name")} />
      {licences.isPending ? (
        <Loading />
      ) : licences.isError ? (
        <ErrorMessage onRetry={() => void licences.refetch()}>{licences.error.message}</ErrorMessage>
      ) : shown.length === 0 ? (
        <EmptyState icon={FileBadge}>{q ? t("No licence matches.") : t("No licences recorded yet.")}</EmptyState>
      ) : (
        <>
          {short > 0 && <p className="text-sm">{plural(short, "{count} licence is used on more devices than were paid for.", "{count} licences are used on more devices than were paid for.")}</p>}
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>{t("Name")}</TableHead>
                <TableHead>{t("Used")}</TableHead>
                <TableHead>{t("Owned")}</TableHead>
                <TableHead>{t("Standing")}</TableHead>
                <TableHead>{t("Next end")}</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {shown.map((l) => (
                <TableRow key={l.id}>
                  <TableCell>
                    <Link to="/cmdb/licences/$id" params={{ id: l.id }} className={linkClass}>
                      {l.name}
                    </Link>
                  </TableCell>
                  <TableCell className="tabular-nums">{l.used.toLocaleString(locale())}</TableCell>
                  <TableCell className="tabular-nums">{ownedLabel(l.owned)}</TableCell>
                  <TableCell>
                    <Standing licence={l} />
                  </TableCell>
                  <TableCell>{l.expiresOn ? formatDay(l.expiresOn) : "—"}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </>
      )}
    </section>
  );
}

type Product = Pick<Licence["products"][number], "id" | "name" | "publisher">;

function ProductPicker({ chosen, onChange }: { chosen: readonly Product[]; onChange: (products: readonly Product[]) => void }) {
  const [text, setText] = useState("");
  const q = useSettled(text.trim());
  const software = useSoftwareList(q);
  const found = q === "" ? [] : (software.data?.pages[0]?.items.filter((s) => !chosen.some((c) => c.id === s.id)).slice(0, 10) ?? []);
  return (
    <FormSection title={t("Programs it covers")} icon={Package}>
      {chosen.length > 0 && (
        <ul className="grid gap-1">
          {chosen.map((p) => (
            <li key={p.id} className="flex items-center justify-between gap-2 text-sm">
              <span>
                {p.name} {p.publisher && <span className="text-xs text-muted-foreground">({p.publisher})</span>}
              </span>
              <Button size="sm" variant="ghost" aria-label={t("Remove {name}|from a list", { name: p.name })} onClick={() => onChange(chosen.filter((c) => c !== p))}>
                {t("Remove")}
              </Button>
            </li>
          ))}
        </ul>
      )}
      <Input aria-label={t("Find a program")} placeholder={t("Find installed software by name or publisher")} value={text} maxLength={200} onChange={(e) => setText(e.target.value)} />
      {software.isError && q !== "" && <ErrorMessage onRetry={() => void software.refetch()}>{software.error.message}</ErrorMessage>}
      {q !== "" && software.isSuccess && found.length === 0 && <p className="text-sm text-muted-foreground">{t("No other installed software matches.")}</p>}
      {found.length > 0 && (
        <ul className="grid gap-1" aria-label={t("Found software")}>
          {found.map((s) => (
            <li key={s.id} className="flex items-center justify-between gap-2 text-sm">
              <span>
                {s.name} <span className="text-xs text-muted-foreground">({[s.publisher, plural(s.devices, "{count} device", "{count} devices")].filter(Boolean).join(", ")})</span>
              </span>
              <Button size="sm" variant="outline" aria-label={t("Add {name}", { name: s.name })} onClick={() => onChange([...chosen, s])}>
                {t("Add")}
              </Button>
            </li>
          ))}
        </ul>
      )}
    </FormSection>
  );
}

interface PurchaseRow {
  key: number;
  /** Empty for any number of devices. */
  quantity: string;
  startsOn: string;
  expiresOn: string;
  reference: string;
}

const toRow = (p: LicencePurchase, key: number): PurchaseRow => ({
  key,
  quantity: p.quantity?.toString() ?? "",
  startsOn: p.startsOn ?? "",
  expiresOn: p.expiresOn ?? "",
  reference: p.reference ?? "",
});

const toPurchase = (r: PurchaseRow): LicencePurchase => ({
  quantity: r.quantity === "" ? null : Number(r.quantity),
  startsOn: r.startsOn || null,
  expiresOn: r.expiresOn || null,
  reference: r.reference.trim() || null,
});

function Editor({ start, onDone }: { start?: Licence; onDone: () => void }) {
  const navigate = useNavigate();
  const save = useSaveLicence();
  // The version shown when the form opened: a refetch mustn't pair these values with a newer one.
  const [existing] = useState(start && { id: start.id, version: start.version });
  const [name, setName] = useState(start?.name ?? "");
  const [notes, setNotes] = useState(start?.notes ?? "");
  const [products, setProducts] = useState<readonly Product[]>(start?.products ?? []);
  const [rows, setRows] = useState<readonly PurchaseRow[]>(() => (start ? start.purchases.map(toRow) : [toRow({ quantity: 1, startsOn: null, expiresOn: null, reference: null }, 0)]));
  const [dirty, setDirty] = useState(false);
  useUnsavedWarning(dirty);

  const errors = fieldErrors(save.error);
  const problem =
    save.error instanceof ApiError && save.error.status === 412
      ? t("Someone else changed this licence. Reload the page to see their change, then save again.")
      : save.error && Object.keys(errors).length === 0
        ? save.error.message
        : undefined;
  const changeRows = (next: readonly PurchaseRow[]) => {
    setRows(next);
    setDirty(true);
  };
  const changeRow = (row: PurchaseRow, part: Partial<PurchaseRow>) => changeRows(rows.map((r) => (r === row ? { ...r, ...part } : r)));

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    save.mutate(
      { request: { name, notes: notes.trim() || null, products: products.map((p) => p.id), purchases: rows.map(toPurchase) }, ...(existing && { existing }) },
      {
        onSuccess: (saved) => {
          setDirty(false);
          if (existing) onDone();
          else void navigate({ to: "/cmdb/licences/$id", params: { id: saved.id }, ignoreBlocker: true });
        },
      },
    );
  };

  return (
    <section className="mx-auto grid w-full max-w-4xl gap-4">
      <PageHeader back={back} title={start ? t("Edit {name}", { name: start.name }) : t("New licence")} />
      <Card>
        <form noValidate aria-label={t("Licence")} className="grid gap-4" onSubmit={submit}>
          <FormSection title={t("Basics")} icon={FileText}>
            <FormRow id="licence-name" label={t("Name")} required message={errors.name}>
              <Input
                id="licence-name"
                value={name}
                maxLength={200}
                onChange={(e) => {
                  setName(e.target.value);
                  setDirty(true);
                }}
                {...invalidProps("licence-name", errors.name)}
              />
            </FormRow>
            <FormRow id="licence-notes" label={t("Notes")} message={errors.notes}>
              <Textarea
                id="licence-notes"
                rows={3}
                value={notes}
                maxLength={2000}
                onChange={(e) => {
                  setNotes(e.target.value);
                  setDirty(true);
                }}
                {...invalidProps("licence-notes", errors.notes)}
              />
            </FormRow>
          </FormSection>
          <ProductPicker
            chosen={products}
            onChange={(next) => {
              setProducts(next);
              setDirty(true);
            }}
          />
          {errors.products && (
            <p role="alert" className="text-sm text-destructive">
              {errors.products}
            </p>
          )}
          <FormSection title={t("Purchases")} icon={Receipt}>
            {rows.map((row, i) => {
              const at = `purchases[${i}]`;
              const message = errors[`${at}.quantity`] ?? errors[`${at}.expiresOn`] ?? errors[`${at}.reference`] ?? errors[at];
              const position = i + 1;
              return (
                <div key={row.key} className="grid gap-2 rounded-md border p-3 sm:grid-cols-2 lg:grid-cols-[8rem_10rem_10rem_1fr_auto]">
                  <label className="grid content-start gap-1 text-xs text-muted-foreground">
                    {t("Devices")}
                    <Input aria-label={t("Purchase {position} devices", { position })} type="number" min={1} placeholder={t("Any")} value={row.quantity} onChange={(e) => changeRow(row, { quantity: e.target.value })} />
                  </label>
                  <label className="grid content-start gap-1 text-xs text-muted-foreground">
                    {t("From")}
                    <Input aria-label={t("Purchase {position} from", { position })} type="date" value={row.startsOn} onChange={(e) => changeRow(row, { startsOn: e.target.value })} />
                  </label>
                  <label className="grid content-start gap-1 text-xs text-muted-foreground">
                    {t("Until")}
                    <Input aria-label={t("Purchase {position} until", { position })} type="date" value={row.expiresOn} onChange={(e) => changeRow(row, { expiresOn: e.target.value })} />
                  </label>
                  <label className="grid content-start gap-1 text-xs text-muted-foreground">
                    {t("Order or agreement")}
                    <Input aria-label={t("Purchase {position} reference", { position })} value={row.reference} maxLength={200} onChange={(e) => changeRow(row, { reference: e.target.value })} />
                  </label>
                  <Button size="sm" variant="ghost" className="self-end" aria-label={t("Remove purchase {position}", { position })} onClick={() => changeRows(rows.filter((r) => r !== row))}>
                    {t("Remove")}
                  </Button>
                  {message && (
                    <p role="alert" className="text-sm text-destructive sm:col-span-full">
                      {message}
                    </p>
                  )}
                </div>
              );
            })}
            <p className="text-xs text-muted-foreground">{t("Leave the number of devices empty for a site licence. Don't record licence keys here.")}</p>
            <Button
              size="sm"
              variant="outline"
              className="w-fit"
              disabled={rows.length >= maxPurchases}
              onClick={() => changeRows([...rows, toRow({ quantity: 1, startsOn: null, expiresOn: null, reference: null }, Math.max(-1, ...rows.map((r) => r.key)) + 1)])}
            >
              {t("Add a purchase")}
            </Button>
          </FormSection>
          {problem && (
            <FormAlert>
              {problem}
            </FormAlert>
          )}
          <FormActions>
            <Button type="submit" disabled={save.isPending}>
              {save.isPending ? t("Saving…") : t("Save licence")}
            </Button>
            <Button variant="outline" disabled={save.isPending} onClick={onDone}>
              {t("Cancel")}
            </Button>
          </FormActions>
        </form>
      </Card>
    </section>
  );
}

export function NewLicencePage() {
  const navigate = useNavigate();
  return <Editor onDone={() => void navigate({ to: "/cmdb/licences" })} />;
}

export function LicencePage({ id }: { id: string }) {
  const navigate = useNavigate();
  const licence = useLicence(id);
  const remove = useDeleteLicence();
  const canManage = canManageLicences(useMe().data);
  const [editing, setEditing] = useState(false);
  if (licence.isPending) return <Loading />;
  if (licence.isError) return <ErrorMessage onRetry={() => void licence.refetch()}>{licence.error.message}</ErrorMessage>;
  const l = licence.data;
  if (editing) return <Editor start={l} onDone={() => setEditing(false)} />;
  const askToDelete = async () => {
    if (!(await confirmAction({ title: t("Delete “{name}”?", { name: l.name }), description: t("Its purchases are deleted with it. The software stays on the devices."), action: t("Delete licence") }))) return;
    remove.mutate({ id: l.id, version: l.version }, { onSuccess: () => void navigate({ to: "/cmdb/licences" }) });
  };
  return (
    <section className="grid gap-4">
      <PageHeader
        back={back}
        title={l.name}
        actions={
          canManage && (
            <>
              <Button variant="outline" onClick={() => setEditing(true)}>
                {t("Edit")}
              </Button>
              <Button variant="destructive-outline" disabled={remove.isPending} onClick={() => void askToDelete()}>
                {t("Delete")}
              </Button>
            </>
          )
        }
      />
      {remove.error && <ErrorMessage>{remove.error.message}</ErrorMessage>}
      <Card className="flex flex-wrap items-center gap-x-8 gap-y-3">
        <p className="text-sm text-muted-foreground">
          <span className="block text-2xl font-semibold text-foreground">{l.used.toLocaleString(locale())}</span> {plural(l.used, "device uses it", "devices use it")}
        </p>
        <p className="text-sm text-muted-foreground">
          <span className="block text-2xl font-semibold text-foreground">{ownedLabel(l.owned)}</span> {t("owned today")}
        </p>
        <Standing licence={l} />
      </Card>
      <div className="grid items-start gap-4 lg:grid-cols-2">
        <Card className="grid gap-3">
          <CardTitle>{t("Programs it covers")}</CardTitle>
          {l.products.length === 0 ? (
            <p className="text-sm text-muted-foreground">{t("None yet, so nothing is counted.")}</p>
          ) : (
            <ul className="grid gap-1 text-sm">
              {l.products.map((p) => (
                <li key={p.id} className="flex justify-between gap-2">
                  <Link to="/cmdb/software/$id" params={{ id: p.id }} className={linkClass}>
                    {p.name}
                  </Link>
                  <span className="text-muted-foreground">{plural(p.devices, "{count} device", "{count} devices")}</span>
                </li>
              ))}
            </ul>
          )}
        </Card>
        <Card className="grid gap-3">
          <CardTitle>{t("Purchases")}</CardTitle>
          {l.purchases.length === 0 ? (
            <p className="text-sm text-muted-foreground">{t("None recorded.")}</p>
          ) : (
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>{t("Devices")}</TableHead>
                  <TableHead>{t("From")}</TableHead>
                  <TableHead>{t("Until")}</TableHead>
                  <TableHead>{t("Order or agreement")}</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {l.purchases.map((p, i) => (
                  <TableRow key={i}>
                    <TableCell>{ownedLabel(p.quantity)}</TableCell>
                    <TableCell>{p.startsOn ? formatDay(p.startsOn) : "—"}</TableCell>
                    <TableCell>{p.expiresOn ? formatDay(p.expiresOn) : "—"}</TableCell>
                    <TableCell>{p.reference ?? "—"}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          )}
        </Card>
      </div>
      {l.notes && (
        <Card className="grid gap-2">
          <CardTitle>{t("Notes")}</CardTitle>
          <p className="text-sm whitespace-pre-wrap">{l.notes}</p>
        </Card>
      )}
    </section>
  );
}
