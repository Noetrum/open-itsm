import { t } from "@/i18n/i18n";

/** The star after a required field's label, read out as "(required)". */
export function RequiredMark() {
  return (
    <>
      {" "}
      <span className="text-destructive" aria-hidden="true">
        *
      </span>
      <span className="sr-only">{t("(required)")}</span>
    </>
  );
}
