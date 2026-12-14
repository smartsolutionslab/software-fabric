## Forms: React Hook Form

- `useForm({ resolver: {{ if project["frontend.validation"] == "valibot" }}valibotResolver{{ else }}zodResolver{{ end }}(schema) })`; register inputs with `{...register('field')}` and show `formState.errors` next to the field with `role="alert"`.
- One schema per form, next to the form; reuse it for the API request type where they match.
{{~ if project["frontend.framework"] == "react" && project["frontend.ui-library"] == "shadcn" ~}}
- Wrap each control in `<FormField id="invoice-note" label="Note" description="…" error={errors.note?.message}>{(control) => <Textarea {...control} {...register('note')} />}</FormField>` (`@/components/ui/form-field`): it labels the control, announces the error and ties the hint and the error to it with `aria-describedby` and `aria-invalid`. Controls: `Input`, `Textarea` (`@/components/ui/textarea`) and, for a short fixed list, `NativeSelect` (`@/components/ui/native-select`) with `<option>`s. Never write a label or an error paragraph by hand.
{{~ end ~}}
