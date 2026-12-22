/**
 * Gives a request the same id until it succeeds, so sending it again after a lost
 * connection or a double tap saves it once. Changed details get a new id.
 */
export function createRequestIds(newId: () => string | undefined = () => crypto.randomUUID?.()) {
  let last: { details: string; id: string | undefined } | null = null;

  return {
    for(details: unknown): string | undefined {
      const text = JSON.stringify(details);
      if (last?.details !== text) last = { details: text, id: newId() };
      return last.id;
    },
    done() {
      last = null;
    },
  };
}
