## Frontend state: Redux Toolkit

- Server data: use the generated RTK Query hooks; never copy responses into a slice.
- Client state: one slice per concern, created with `createSlice`, registered in `src/store.ts`.
- In components use `useAppSelector` / `useAppDispatch` from `@/hooks`, not the untyped `useSelector` / `useDispatch`.
- Await a mutation through `settle(trigger(...).unwrap())` from `@/lib/settle` when the screen acts on its outcome: it answers `{ ok: true, value }` or `{ ok: false, error }` instead of rejecting, so branch on `ok` rather than wrapping the call in `try`.
