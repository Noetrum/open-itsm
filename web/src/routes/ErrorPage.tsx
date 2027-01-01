import { Link, type ErrorComponentProps } from "@tanstack/react-router";
import { Compass, TriangleAlert } from "lucide-react";
import { Button, buttonVariants } from "@/components/ui/button";
import { PageTitle } from "@/components/ui/PageTitle";
import { t } from "@/i18n/i18n";

/** Shown inside the layout when a page fails in a way it doesn't handle itself, so navigation keeps working. */
export function ErrorPage({ error }: ErrorComponentProps) {
  return (
    <section className="mx-auto grid max-w-md justify-items-center gap-4 py-16 text-center">
      <TriangleAlert aria-hidden="true" className="size-10 text-destructive" strokeWidth={1.5} />
      <PageTitle>{t("This page couldn't be shown")}</PageTitle>
      <p className="text-sm text-muted-foreground">{t("Reload it to try again. If it keeps happening, tell your administrator what you were doing.")}</p>
      <div className="flex flex-wrap justify-center gap-2">
        <Button onClick={() => window.location.reload()}>{t("Reload the page")}</Button>
        <Link to="/" className={buttonVariants({ variant: "outline" })}>
          {t("Go to the start page")}
        </Link>
      </div>
      <details className="text-sm text-muted-foreground">
        <summary className="cursor-pointer">{t("Technical details")}</summary>
        <p className="mt-2 font-mono text-xs break-words">{error instanceof Error ? error.message : String(error)}</p>
      </details>
    </section>
  );
}

export function NotFoundPage() {
  return (
    <section className="mx-auto grid max-w-md justify-items-center gap-4 py-16 text-center">
      <Compass aria-hidden="true" className="size-10 text-muted-foreground" strokeWidth={1.5} />
      <PageTitle>{t("Page not found")}</PageTitle>
      <p className="text-sm text-muted-foreground">{t("The address may be mistyped, or the page may have moved.")}</p>
      <Link to="/" className={buttonVariants()}>
        {t("Go to the start page")}
      </Link>
    </section>
  );
}
