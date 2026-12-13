# Forms: React Hook Form

**Status:** Accepted (generated)

## Decision

Forms use React Hook Form with the validation library's resolver: the schema validates, the form stays uncontrolled for performance.
{{~ if project["frontend.framework"] == "react" && project["frontend.ui-library"] == "shadcn" ~}}

A field is a `FormField` (`src/components/ui/form-field.tsx`): its label, its control, a hint and its error, which it announces as an alert and ties to the control with `aria-describedby` and `aria-invalid`. The control is rendered by the field's child function, so `register(...)` spreads onto it as onto a plain input. With it come the registry's `Textarea` and `NativeSelect` (#929).
{{~ end ~}}
