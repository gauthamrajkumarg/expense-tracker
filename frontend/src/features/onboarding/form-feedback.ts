import type { FieldErrors } from "./adapter";
export function requiredErrors(form: HTMLFormElement): FieldErrors {
  const errors: FieldErrors = {};
  for (const control of Array.from(form.elements)) {
    if (
      (control instanceof HTMLInputElement ||
        control instanceof HTMLSelectElement) &&
      control.validity.valueMissing
    )
      errors[control.name] = ["Please complete this field."];
  }
  return errors;
}
export function focusFeedback(form: HTMLFormElement, errors: FieldErrors) {
  const control = Array.from(form.elements).find(
    (element) =>
      (element instanceof HTMLInputElement ||
        element instanceof HTMLSelectElement ||
        element instanceof HTMLTextAreaElement) &&
      errors[element.name],
  );
  if (control instanceof HTMLElement) control.focus();
  else form.querySelector<HTMLElement>('[role="alert"]')?.focus();
}
