import { useCallback, useEffect, useReducer, useRef } from 'react';

/** Where focus may go: an element, its id, or nothing (a neighbour that did not exist). */
export type FocusTarget = HTMLElement | string | null | undefined;

function resolve(target: FocusTarget): HTMLElement | null {
  if (typeof target === 'string') {
    return document.getElementById(target);
  }

  return target?.isConnected === true ? target : null;
}

// A target still in the page may take no focus (a disabled button), so each is tried until focus lands on one.
function focusFirst(targets: FocusTarget[]) {
  for (const element of targets.map(resolve)) {
    element?.focus();
    if (element !== null && document.activeElement === element) {
      return;
    }
  }
}

/**
 * Moves focus, once the page has rendered, to the first of the targets still in it that takes it: after a row is
 * removed, the row that took its place, the one before it, then the list's heading (give it `tabIndex={-1}`); after a
 * dialog closes, the button that opened it. Without it focus falls to the page's body when the focused element goes.
 */
export function useFocusAfter() {
  const pending = useRef<FocusTarget[] | null>(null);
  const [, rendered] = useReducer((count: number) => count + 1, 0);

  useEffect(() => {
    const targets = pending.current;
    if (targets === null) {
      return;
    }

    pending.current = null;
    focusFirst(targets);
  });

  return useCallback((...targets: FocusTarget[]) => {
    pending.current = targets;
    rendered();
  }, []);
}
