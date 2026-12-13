import type { ReactNode } from 'react';

/** What a field gives its control: spread onto it, the control is labelled, described and marked invalid. */
export interface FieldControl {
  id: string;
  'aria-invalid'?: true;
  'aria-describedby'?: string;
}

interface FormFieldProps {
  /** The control's id, which the label names. */
  id: string;
  label: string;
  /** A hint below the control, such as its limits. */
  description?: ReactNode;
  /** The field's error, `formState.errors.<field>?.message`: announced, and the control is invalid while it shows. */
  error?: string;
  /** Renders the control: `{(control) => <Textarea {...control} {...register('note')} />}`. */
  children: (control: FieldControl) => ReactNode;
}

/** A form's field: its label, its control, a hint and its error, tied together for screen readers. */
export function FormField({ id, label, description, error, children }: FormFieldProps) {
  const descriptionId = `${id}-description`;
  const errorId = `${id}-error`;
  const invalid = error !== undefined && error !== '';
  const describedBy = [description === undefined ? '' : descriptionId, invalid ? errorId : '']
    .filter((part) => part !== '')
    .join(' ');

  return (
    <div data-slot="form-field" className="flex flex-col gap-2">
      <label htmlFor={id} className="text-body font-medium">
        {label}
      </label>
      {children({
        id,
        ...(invalid ? { 'aria-invalid': true } : {}),
        ...(describedBy === '' ? {} : { 'aria-describedby': describedBy }),
      })}
      {description !== undefined && (
        <p id={descriptionId} className="text-caption text-muted-foreground">
          {description}
        </p>
      )}
      {invalid && (
        <p id={errorId} role="alert" className="text-caption text-destructive">
          {error}
        </p>
      )}
    </div>
  );
}
