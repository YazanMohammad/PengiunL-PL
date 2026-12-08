import { apiSession } from './session';

let revision = 0;
const listeners = new Set<() => void>();

// Reconcile shared views when a mutation outlives its initiating dialog, but
// never carry a previous bearer session's completion into a replacement one.
export function invalidateDetachedLibraryMutation(generation: number) {
  const session = apiSession.getSnapshot();
  if (!session.connected || session.generation !== generation) return;
  revision += 1;
  for (const listener of listeners) listener();
}

export const libraryChanges = {
  getSnapshot: () => revision,
  subscribe(listener: () => void) {
    listeners.add(listener);
    return () => { listeners.delete(listener); };
  },
};
