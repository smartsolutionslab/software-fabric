{{~ if project["frontend.framework"] == "vue" ~}}
## Frontend state: TanStack Query

- Server data: use the API client's query hooks (generated where the client generates them); never copy their data into a `ref`, a `reactive` or a module variable.
- After a mutation, invalidate the queries it affects with `useQueryClient().invalidateQueries({ queryKey: ... })`{{ if project["frontend.api-client"] == "openapi-fetch" }}, using the key each query was made with (`['/billing/notes']`).{{ else }}, using the generated `get...QueryKey()` functions.{{ end }}
- Client state (UI, selections, drafts) is Vue state: `ref` / `reactive` in the component, `provide` / `inject` when screens share it. No store library; lint refuses Pinia, Vuex, MobX, swrv and Apollo.
- The query client (`src/providers/query.ts`) asks a 4xx answer other than 408 and 429 once, and any other failure three more times at most. Do not set `retry` on a query; a component test that renders a generated hook installs `VueQueryPlugin` with the same client, `global: { plugins: [[VueQueryPlugin, { queryClient: createQueryClient({ retryDelay: 0 }) }]] }` (`@/providers/query`), so a failure shows at once.
- Await a mutation through `settle(mutateAsync(...))` from `@/lib/settle` when the screen acts on its outcome: it answers `{ ok: true, value }` or `{ ok: false, error }` instead of rejecting, so branch on `ok` rather than wrapping the call in `try`.
{{~ if project["frontend.ui-library"] == "shadcn-vue" && project["frontend.architecture"] == "spa" && object.has_key(project, "frontend.routing") && project["frontend.routing"] == "vue-router" ~}}
- The query client (`src/providers/query.ts`) reports with `notify.failure` what nothing else would: a refetch that fails while the query still shows data, and a mutation that fails without an `onError` of its own; a first load that fails is the screen's `LoadFailure`, and a 401 is the sign-in client's. Give a mutation its own `onError` when the screen says something better. Change the defaults through `createQueryClient({ onQueryError, onMutationError })`, never by catching and swallowing errors in a screen.
{{~ end ~}}
{{~ else ~}}
## Frontend state: TanStack Query

- Server data: use the API client's query hooks (generated where the client generates them); never copy their data into `useState`, a context or a module variable.
- After a mutation, invalidate the queries it affects with `useQueryClient().invalidateQueries({ queryKey: ... })`{{ if project["frontend.api-client"] == "openapi-fetch" }}, using the key each query was made with (`['/billing/notes']`).{{ else }}, using the generated `get...QueryKey()` functions.{{ end }}
- Client state (UI, selections, drafts) is React state: `useState` / `useReducer`, a context when screens share it. No store library; lint refuses Redux, Zustand, MobX, Jotai, Recoil, Valtio, SWR and Apollo.
- The query client (`src/providers/query.tsx`) asks a 4xx answer other than 408 and 429 once, and any other failure three more times at most. Do not set `retry` on a query; a component test that renders a generated hook wraps it in `<QueryClientProvider client={createQueryClient({ retryDelay: 0 })}>` (`@/providers/query`), the same client without the wait between attempts.
- Await a mutation through `settle(mutateAsync(...))` from `@/lib/settle` when the screen acts on its outcome: it answers `{ ok: true, value }` or `{ ok: false, error }` instead of rejecting, so branch on `ok` rather than wrapping the call in `try`.
{{~ if project["frontend.ui-library"] == "shadcn" && project["frontend.architecture"] == "spa" && object.has_key(project, "frontend.routing") && (project["frontend.routing"] == "react-router" || project["frontend.routing"] == "tanstack-router") ~}}
- The query client (`src/providers/query.tsx`) reports with `notify.failure` what nothing else would: a refetch that fails while the query still shows data, and a mutation that fails without an `onError` of its own; a first load that fails is the screen's `LoadFailure`, and a 401 is the sign-in client's. Give a mutation its own `onError` when the screen says something better. Change the defaults through `createQueryClient({ onQueryError, onMutationError })`, never by catching and swallowing errors in a screen.
{{~ end ~}}
{{~ end ~}}