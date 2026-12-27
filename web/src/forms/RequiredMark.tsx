/** The star after a required field's label, read out as "(required)". */
export function RequiredMark() {
  return (
    <>
      {" "}
      <span className="text-destructive" aria-hidden="true">
        *
      </span>
      <span className="sr-only">(required)</span>
    </>
  );
}
