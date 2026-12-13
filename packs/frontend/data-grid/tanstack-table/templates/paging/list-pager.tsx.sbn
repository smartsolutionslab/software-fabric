import { Button } from './button';

/** Where a page of rows sits in the whole list: a `PagedResult` as the host answers it, whose numbers may be strings. */
interface Paging {
  page: number | string;
  pageSize: number | string;
  totalCount: number | string;
}

interface ListPagerProps {
  /** The page the list shows: its `PagedResult`. */
  paging: Paging;
  /** Asks the list's owner for another page, such as `usePageAddress().goToPage`; the pager does not page itself. */
  onPageChange: (page: number) => void;
}

/**
 * Below a list longer than a page: which page it shows of how many, and the page before and after. A page past the end,
 * as after its last row was deleted, keeps the way back, to the list's last page.
 */
export function ListPager({ paging, onPageChange }: ListPagerProps) {
  const page = Number(paging.page);
  const pages = Math.ceil(Number(paging.totalCount) / Number(paging.pageSize));
  if (pages <= 1 && page <= 1) {
    return null;
  }

  return (
    <nav aria-label="Pages" data-slot="list-pager" className="flex items-center justify-end gap-2">
      <Button
        type="button"
        variant="outline"
        size="sm"
        disabled={page <= 1}
        onClick={() => onPageChange(Math.min(page - 1, Math.max(pages, 1)))}
      >
        Previous page
      </Button>
      <span className="text-caption text-muted-foreground tabular-nums">
        Page {page} of {pages}
      </span>
      <Button type="button" variant="outline" size="sm" disabled={page >= pages} onClick={() => onPageChange(page + 1)}>
        Next page
      </Button>
    </nav>
  );
}
