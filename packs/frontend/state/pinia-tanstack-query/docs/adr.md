# Frontend state: Pinia and TanStack Query

**Status:** Accepted (generated)

## Decision

Two kinds of state, two places. Server data lives in TanStack Query's cache (`@tanstack/vue-query`, one `QueryClient` installed in `src/providers/query.ts`); components read it with query hooks and change it with mutations, the API client's generated ones where it generates them. Client state that several screens share (an open dialog, a selection, a draft) lives in Pinia stores (`src/stores/`), installed in `src/providers/pinia.ts`; state one component needs stays in it.

## Consequences

- A store never holds a copy of server data: after a mutation, invalidate the queries it changes ({{ if project["frontend.api-client"] == "openapi-fetch" }}`queryClient.invalidateQueries({ queryKey: ['/billing/notes'] })`{{ else }}`queryClient.invalidateQueries({ queryKey: getGetBillingNotesQueryKey() })`{{ end }}).
- The query client asks a 4xx answer other than 408 (timeout) and 429 (rate limit) once: it would only come again, while the page shows its skeleton. Any other failure is retried as TanStack Query's default does, three times at most.
- Component tests install the plugins they need: `VueQueryPlugin` with a fresh client from `createQueryClient`, the app's own without the wait between attempts, for a screen using a generated hook, `createPinia()` for one using a store.
- The gate is a lint rule: importing another store library (Vuex, MobX) or another server-data cache (swrv, Apollo, Pinia Colada) fails `pnpm lint`. It sees imports only; server data copied into a store is for review.

A screen that acts on a mutation's outcome awaits it through `settle` (`src/lib/settle.ts`), which answers `{ ok: true, value }` or `{ ok: false, error }` instead of rejecting: generated projects wrote that wrapper by hand, once per mutation (#929).

{{~ if project["frontend.ui-library"] == "shadcn-vue" && project["frontend.architecture"] == "spa" && object.has_key(project, "frontend.routing") && project["frontend.routing"] == "vue-router" ~}}
With the app's notify (shadcn or shadcn-vue in a single-page app), the query client's caches report failures nothing else would (owner, 2026-12-09, #929): `QueryCache`'s `onError` reports a refetch that fails while the query still shows data, which the page keeps showing, and `MutationCache`'s reports a mutation without an `onError` of its own, each with `notify.failure`. A first load that fails is shown by the screen (`LoadFailure`), a mutation that handles its failure says it itself, and a 401 the sign-in client took over (`ApiError.signingIn`: it is signing the user in again) is left to it, while without browser sign-in a 401 is reported like any other failure (owner decision of 2026-12-13 on #954). `createQueryClient({ onQueryError, onMutationError })` replaces either default. A mutation's own `onError` is the one on its hook: TanStack Query keeps an `onError` given to `mutate` or `mutateAsync` out of the mutation's options, where the cache cannot see it, so lint refuses one there, and options it cannot read (review of #954). It knows a mutation by its hook, imported by name, renamed or not, or reached through a namespace import (`query.useMutation`, `query['useMutation']`, an optional call); it does not follow a hook re-exported by a module of the project's own, nor a mutation handed to another variable or a parameter, or returned by a function of the project's own.
{{~ end ~}}
