## Forms: vee-validate

- `useForm({ validationSchema: toTypedSchema(schema), initialValues: { ... } })` with `toTypedSchema` from `@/forms/toTypedSchema`, and an initial value for every field, so an untouched field fails with the schema's message and not as missing; bind inputs with `const [name, nameAttributes] = defineField('name')` and `v-model="name" v-bind="nameAttributes"`, and show `errors.name` next to the field with `role="alert"`.
- Submit through `handleSubmit((values) => ...)`; `values` is the schema's output, already trimmed and coerced.
- One schema per form, next to the form; reuse it for the API request type where they match. Do not install `@vee-validate/{{ if project["frontend.validation"] == "valibot" }}valibot{{ else }}zod{{ end }}`, FormKit or TanStack Form (lint refuses them).
{{~ if project["frontend.framework"] == "vue" && project["frontend.ui-library"] == "shadcn-vue" ~}}
- Wrap each control in `<FormField id="invoice-note" label="Note" description="…" :error="errors.note">` (`@/components/ui/form-field`) and bind what its slot gives to the control: `<template #default="{ control }"><Textarea v-model="note" v-bind="{ ...control, ...noteAttributes }" /></template>`. It labels the control, announces the error and ties the hint and the error to it with `aria-describedby` and `aria-invalid`. Controls: `Input`, `Textarea` (`@/components/ui/textarea`) and, for a short fixed list, `NativeSelect` (`@/components/ui/native-select`) with `<option>`s. Never write a label or an error paragraph by hand.
{{~ end ~}}
