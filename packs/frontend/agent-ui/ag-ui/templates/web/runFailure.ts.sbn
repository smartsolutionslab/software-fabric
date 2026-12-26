/**
 * What the user is told about a run that failed. The host refuses one with problem details whose title is written for
 * the user and which carry a code; any other answer comes from the way to it, and its body is not shown.
 */
export function runFailure(error: unknown): string {
  if (!(error instanceof Error)) {
    return String(error);
  }

  if (!('status' in error) || typeof error.status !== 'number') {
    return error.message;
  }

  return (
    refusalTitle('payload' in error ? error.payload : undefined) ??
    `The server answered ${error.status} without saying why. Try again, or start a new conversation.`
  );
}

/** The title of the host's refusal, which the AG-UI client hands over as text unless its type is application/json. */
function refusalTitle(payload: unknown): string | undefined {
  const problem = typeof payload === 'string' ? parse(payload) : payload;
  return typeof problem === 'object' &&
    problem !== null &&
    'code' in problem &&
    'title' in problem &&
    typeof problem.title === 'string'
    ? problem.title
    : undefined;
}

function parse(text: string): unknown {
  try {
    return JSON.parse(text);
  } catch {
    return undefined;
  }
}
