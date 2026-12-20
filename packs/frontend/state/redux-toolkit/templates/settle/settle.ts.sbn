/** A mutation's outcome as a value: what it answered, or why it failed. */
export type Settled<T> = { ok: true; value: T } | { ok: false; error: unknown };

/**
 * Awaits RTK Query's `trigger(...).unwrap()` and returns its outcome instead of rejecting, so the caller
 * branches on `ok` (a failure reported in its own words, a form left filled) instead of wrapping each call in try.
 */
export async function settle<T>(promise: Promise<T>): Promise<Settled<T>> {
  try {
    return { ok: true, value: await promise };
  } catch (error) {
    return { ok: false, error };
  }
}
