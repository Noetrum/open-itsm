import type { ReactNode } from "react";
import { PageTitle } from "./PageTitle";

interface PageHeaderProps {
  title: ReactNode;
  description?: ReactNode;
  /** A link to the page above. */
  back?: ReactNode;
  actions?: ReactNode;
}

export function PageHeader({ title, description, back, actions }: PageHeaderProps) {
  return (
    <div className="flex flex-wrap items-end justify-between gap-x-6 gap-y-3">
      <div className="min-w-0 flex-1 basis-72">
        {back}
        <PageTitle>{title}</PageTitle>
        {description && <p className="mt-1 max-w-prose text-sm text-muted-foreground">{description}</p>}
      </div>
      {actions && <div className="flex flex-wrap items-end gap-2">{actions}</div>}
    </div>
  );
}
