import type { ReactNode } from 'react';
import { Button } from './button';

interface LoadFailureProps {
  /** One sentence: what could not be loaded. */
  children?: ReactNode;
  /** Asks the query again, such as its `refetch`. */
  onRetry: () => unknown;
  /** While the query is asked again: Try again cannot be pressed twice. */
  retrying?: boolean;
}

/** What a list or a page shows in place of its data when its query failed with nothing to show: an alert and a retry. */
export function LoadFailure({ children = 'This could not be loaded.', onRetry, retrying = false }: LoadFailureProps) {
  return (
    <div role="alert" data-slot="load-failure" className="flex flex-col items-start gap-2">
      <p className="text-body">{children}</p>
      <Button type="button" variant="outline" disabled={retrying} onClick={() => onRetry()}>
        Try again
      </Button>
    </div>
  );
}
