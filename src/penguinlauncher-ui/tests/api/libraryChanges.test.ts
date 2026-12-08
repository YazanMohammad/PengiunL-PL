import { describe, expect, it, onTestFinished, vi } from 'vitest';
import { apiSession } from '../../src/api/session';
import { invalidateDetachedLibraryMutation, libraryChanges } from '../../src/api/libraryChanges';

describe('detached library cache invalidation', () => {
  it('notifies surviving views in the originating session', () => {
    apiSession.connect('AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA');
    const listener = vi.fn();
    onTestFinished(libraryChanges.subscribe(listener));
    const previous = libraryChanges.getSnapshot();
    invalidateDetachedLibraryMutation(apiSession.getSnapshot().generation);
    expect(listener).toHaveBeenCalledOnce();
    expect(libraryChanges.getSnapshot()).toBe(previous + 1);
  });

  it('never carries an old session mutation into a replacement session', () => {
    apiSession.connect('AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA');
    const generation = apiSession.getSnapshot().generation;
    apiSession.connect('BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBA');
    const listener = vi.fn();
    onTestFinished(libraryChanges.subscribe(listener));
    invalidateDetachedLibraryMutation(generation);
    expect(listener).not.toHaveBeenCalled();
  });

  it('does not notify disconnected views or retain removed subscribers', () => {
    apiSession.connect('AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA');
    const generation = apiSession.getSnapshot().generation;
    const listener = vi.fn();
    const unsubscribe = libraryChanges.subscribe(listener);
    unsubscribe();
    invalidateDetachedLibraryMutation(generation);
    apiSession.invalidate(generation);
    invalidateDetachedLibraryMutation(generation);
    expect(listener).not.toHaveBeenCalled();
  });
});
