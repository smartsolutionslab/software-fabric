## UI components: Radix primitives

{{~ if project["frontend.styling"] == "css-modules" ~}}
- Need a component? Build it in `src/components/ui/` from a Radix primitive (`pnpm add @radix-ui/react-dialog --filter app`), the way `button.tsx` is: its styles in `button.module.css` beside it, variants with `cva` over the module's classes, classes joined with `cn` from `@/lib/utils`.
{{~ else ~}}
- Need a component? Build it in `src/components/ui/` from a Radix primitive (`pnpm add @radix-ui/react-dialog --filter app`), styled with Tailwind, the way `button.tsx` is: variants with `cva`, classes merged with `cn` from `@/lib/utils`. There is no theme: name Tailwind's palette colours (`bg-slate-900`, `text-red-600`).
- Show the focus with a ring that names its colour, at full opacity: `focus-visible:ring-2 {{ if project["frontend.design-system"] == "tokens" }}focus-visible:ring-primary`, and `aria-invalid:ring-destructive`{{ else }}focus-visible:ring-slate-500`, and `aria-invalid:ring-red-600`{{ end }} for a refused field. Without a colour the ring takes the text's; see-through (`/50`) or lighter it has less than the 3:1 WCAG asks of it.
{{~ end ~}}
- Give it a test next to it.
- Compose screens from those components; do not install MUI, Ant Design, Mantine, Chakra, Headless UI or React Aria (lint refuses them).
