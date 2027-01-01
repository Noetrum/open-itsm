import { Link } from "@tanstack/react-router";
import { Plus } from "lucide-react";
import { useMe, useTypes } from "@/api/queries";
import { DisclosureMenu, menuLink } from "@/components/DisclosureMenu";
import { canCreate, creatableTypes } from "./creatableTypes";
import { shipped, t } from "@/i18n/i18n";

/** "New" with every type of work item to raise. Hidden from people who can't create any. */
export function NewWorkItemMenu() {
  const me = useMe();
  const types = useTypes();

  if (!canCreate(me.data)) return null;
  return (
    <DisclosureMenu label={<><Plus aria-hidden="true" /> {t("New|item")}</>} panelClassName="right-0">
      {types.isError ? (
        <p role="alert" className="px-3 py-2 text-sm text-destructive">
          {types.error.message}
        </p>
      ) : types.isPending ? (
        <p role="status" className="px-3 py-2 text-sm text-muted-foreground">{t("Loading…")}</p>
      ) : (
        <ul>
          {creatableTypes(types.data).map((t) => (
            <li key={t.key}>
              <Link to="/work-items/new" search={{ type: t.key }} className={menuLink}>
                {shipped(t.name)}
              </Link>
            </li>
          ))}
        </ul>
      )}
    </DisclosureMenu>
  );
}
