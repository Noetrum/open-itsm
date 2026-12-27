/** A field's error message, under the id that `invalidProps` points the field at. Renders nothing without one. */
export function FieldError({ id, message }: { id: string; message?: string }) {
  if (!message) return null;
  return (
    <p id={`${id}-message`} className="text-sm text-destructive">
      {message}
    </p>
  );
}
