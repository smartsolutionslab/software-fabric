{{~ if project["frontend.framework"] == "vue" ~}}
# Frontend state: TanStack Query

**Status:** Accepted (generated)

## Decision

Server data lives in TanStack Query's cache (`@tanstack/vue-query`, one `QueryClient` installed as a plugin in `src/providers/query.ts`). Components read it with query hooks and change it with mutations (the API client's generated ones where it generates them); there is no store library. What is not server data (an open dialog, a selection, a draft) is Vue state: a `ref` in the component, provided and injected when several screens share it.

## Consequences

- After a mutation, invalidate the queries it changes ({{ if project["frontend.api-client"] == "openapi-fetch" }}`queryClient.invalidateQueries({ queryKey: ['/billing/notes'] })`{{ else }}`queryClient.invalidateQueries({ queryKey: getGetBillingNotesQueryKey() })`{{ end }}) instead of patching a copy of the data.
- The query client asks a 4xx answer other than 408 (timeout) and 429 (rate limit) once: it would only come again, while the page shows its skeleton. Any other failure is retried as TanStack Query's default does, three times at most.
- Component tests that render a screen using a generated hook install `VueQueryPlugin` with a fresh client from `createQueryClient`, the app's own, without the wait between attempts.
- The gate is a lint rule: importing a store library (Pinia, Vuex, MobX) or another server-data cache (swrv, Apollo) fails `pnpm lint`. It sees imports only. It does not see server data copied into a `ref` or a provided value, nor a cache that is hand-written; those are for review.
{{~ else ~}}
# Frontend state: TanStack Query

**Status:** Accepted (generated)

## Decision

Server data lives in TanStack Query's cache, one `QueryClient` provided around the app (`src/providers/query.tsx`). Components read it with query hooks and change it with mutations (the API client's generated ones where it generates them); there is no store library. What is not server data (an open dialog, a selection, a draft) is React state: `useState`, `useReducer`, or a context when several screens share it.

## Consequences

- After a mutation, invalidate the queries it changes ({{ if project["frontend.api-client"] == "openapi-fetch" }}`queryClient.invalidateQueries({ queryKey: ['/billing/notes'] })`{{ else }}`queryClient.invalidateQueries({ queryKey: getGetBillingNotesQueryKey() })`{{ end }}) instead of patching a copy of the data.
- The query client asks a 4xx answer other than 408 (timeout) and 429 (rate limit) once: it would only come again, while the page shows its skeleton. Any other failure is retried as TanStack Query's default does, three times at most.
- Component tests that render a screen using a generated hook wrap it in a `QueryClientProvider` with a fresh client from `createQueryClient`, the app's own, without the wait between attempts.
- The gate is a lint rule: importing a store library (Redux, Zustand, MobX, Jotai, Recoil, Valtio) or another server-data cache (SWR, Apollo) fails `pnpm lint`. It sees imports only. It does not see server data copied into `useState` or a context, nor a cache that is hand-written; those are for review.
{{~ end ~}}

A screen that acts on a mutation's outcome awaits it through `settle` (`src/lib/settle.ts`), which answers `{ ok: true, value }` or `{ ok: false, error }` instead of rejecting: generated projects wrote that wrapper by hand, once per mutation (#929).

{{~ if (project["frontend.framework"] == "vue" && project["frontend.ui-library"] == "shadcn-vue" && project["frontend.architecture"] == "spa" && object.has_key(project, "frontend.routing") && project["frontend.routing"] == "vue-router") || (project["frontend.framework"] != "vue" && project["frontend.ui-library"] == "shadcn" && project["frontend.architecture"] == "spa" && object.has_key(project, "frontend.routing") && (project["frontend.routing"] == "react-router" || project["frontend.routing"] == "tanstack-router")) ~}}
With the app's notify (shadcn or shadcn-vue in a single-page app), the query client's caches report failures nothing else would (owner, 2026-12-09, #929): `QueryCache`'s `onError` reports a refetch that fails while the query still shows data, which the page keeps showing, and `MutationCache`'s reports a mutation without an `onError` of its own, each with `notify.failure`. A first load that fails is shown by the screen (`LoadFailure`), a mutation that handles its failure says it itself, and a 401 the sign-in client took over (`ApiError.signingIn`: it is signing the user in again) is left to it, while without browser sign-in a 401 is reported like any other failure (owner decision of 2026-12-13 on #954). `createQueryClient({ onQueryError, onMutationError })` replaces either default. A mutation's own `onError` is the one on its hook: TanStack Query keeps an `onError` given to `mutate` or `mutateAsync` out of the mutation's options, where the cache cannot see it, so lint refuses one there, and options it cannot read (review of #954). It knows a mutation by its hook, imported by name, renamed or not, or reached through a namespace import (`query.useMutation`, `query['useMutation']`, an optional call); it does not follow a hook re-exported by a module of the project's own, nor a mutation handed to another variable or a parameter, or returned by a function of the project's own.
{{~ end ~}}
