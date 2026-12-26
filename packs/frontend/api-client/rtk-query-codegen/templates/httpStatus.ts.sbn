import type { SerializedError } from '@reduxjs/toolkit';
import type { FetchBaseQueryError } from '@reduxjs/toolkit/query/react';

/** The status the host answered with; fetchBaseQuery reports a body it cannot parse under one of its own names. */
export function httpStatus(error: FetchBaseQueryError | SerializedError | undefined) {
  if (error === undefined || !('status' in error)) {
    return undefined;
  }
  return error.status === 'PARSING_ERROR' ? error.originalStatus : error.status;
}
