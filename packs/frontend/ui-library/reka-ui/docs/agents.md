## UI components: Reka UI

{{~ if project["frontend.styling"] == "css-modules" ~}}
- Need a component? Build it in `src/components/ui/` from a Reka UI primitive (`import { DialogRoot, ... } from 'reka-ui'`), the way `BaseButton.vue` is: its styles in `BaseButton.module.css` beside it, variants with `cva` over the module's classes, classes joined with `cn` from `@/lib/utils`.
{{~ else ~}}
- Need a component? Build it in `src/components/ui/` from a Reka UI primitive (`import { DialogRoot, ... } from 'reka-ui'`), styled with Tailwind, the way `BaseButton.vue` is: variants with `cva`, classes merged with `cn` from `@/lib/utils`.
- Show the focus with a ring that names its colour, at full opacity: `focus-visible:ring-2 {{ if project["frontend.design-system"] == "tokens" }}focus-visible:ring-primary`, and `aria-invalid:ring-destructive`{{ else }}focus-visible:ring-slate-500`, and `aria-invalid:ring-red-600`{{ end }} for a refused field. Without a colour the ring takes the text's; see-through (`/50`) or lighter it has less than the 3:1 WCAG asks of it.
{{~ end ~}}
- Name it in more than one word, `Base` first (`BaseDialog.vue`), and give it a test next to it.
- Compose screens from those components; do not install PrimeVue, Vuetify, Quasar, Element Plus, Ant Design Vue, Naive UI or Headless UI (lint refuses them).
