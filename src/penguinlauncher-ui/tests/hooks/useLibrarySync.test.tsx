import React from 'react';
import { act, fireEvent, render, renderHook, screen } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { api } from '../../src/api/client';
import { apiSession } from '../../src/api/session';
import { useLibrarySync } from '../../src/hooks/useLibrarySync';
import { LibrarySyncStatus } from '../../src/components/LibrarySyncStatus';
import type { LibraryAccountStatus, LibraryOperation } from '../../src/types';

const connected: LibraryAccountStatus = { accountId: 'alice', source: 'cached', canSync: true, lastAttemptAt: null, lastSuccessAt: '2026-10-05T10:00:00Z', failureCode: null };
const operation: LibraryOperation = { id: 'op', accountId: 'alice', state: 'pending', startedAt: '2026-10-05T10:00:00Z', finishedAt: null, failureCode: null };
function deferred<T>() { let resolve!: (value: T) => void; const promise = new Promise<T>(done => { resolve = done; }); return { promise, resolve }; }
beforeEach(() => {
  vi.useFakeTimers();
  apiSession.connect('AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA');
  vi.spyOn(api, 'getLibraryStatus').mockResolvedValue({ providers: [{ providerId: 'synthetic', platform: 'Steam', supportsSync: true }], accounts: [connected, { ...connected, accountId: 'bob' }], warningCode: null });
  vi.spyOn(api, 'syncLibrary').mockResolvedValue(operation);
  vi.spyOn(api, 'getLibraryOperation').mockResolvedValue({ ...operation, state: 'running' });
  vi.spyOn(api, 'disconnectLibrary').mockResolvedValue(undefined);
});
afterEach(() => vi.useRealTimers());
const mount = async (onCommitted = vi.fn().mockResolvedValue(undefined)) => {
  const hook = renderHook(({ id }: { id: string | null }) => useLibrarySync(id, onCommitted), { initialProps: { id: 'alice' as string | null } });
  await act(async () => {});
  return { ...hook, onCommitted };
};

it('PassiveRunningStatusExplicitlyTracksExistingSyncAndRefreshesOnSuccess', async () => {
  vi.mocked(api.getLibraryStatus).mockResolvedValue({ providers: [{ providerId: 'synthetic', platform: 'Steam', supportsSync: true }], accounts: [{ ...connected, source: 'syncing' }], warningCode: null });
  vi.mocked(api.syncLibrary).mockResolvedValue({ ...operation, state: 'running' });
  vi.mocked(api.getLibraryOperation).mockResolvedValue({ ...operation, state: 'succeeded', finishedAt: '2026-10-05T10:00:01Z' });
  const onCommitted = vi.fn().mockResolvedValue(undefined);
  function View() { return <LibrarySyncStatus state={useLibrarySync('alice', onCommitted)} />; }
  render(<View />);
  await act(async () => {});
  expect(screen.getByRole('status')).toHaveTextContent('Syncing');
  expect(screen.getByRole('button', { name: 'Track sync' })).toBeEnabled();
  expect(api.syncLibrary).not.toHaveBeenCalled();
  expect(api.getLibraryOperation).not.toHaveBeenCalled();
  await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Track sync' })); });
  expect(api.syncLibrary).toHaveBeenCalledExactlyOnceWith('alice', expect.any(AbortSignal));
  expect(screen.getByRole('button', { name: 'Syncing' })).toBeDisabled();
  await act(async () => { await vi.advanceTimersByTimeAsync(1000); });
  expect(api.getLibraryOperation).toHaveBeenCalledExactlyOnceWith('op', expect.any(AbortSignal));
  expect(onCommitted).toHaveBeenCalledOnce();
});

it('SyncPollsUntilSuccessThenRefreshesOnce', async () => {
  vi.mocked(api.getLibraryOperation).mockResolvedValueOnce({ ...operation, state: 'running' }).mockResolvedValueOnce({ ...operation, state: 'succeeded' });
  const { result, onCommitted } = await mount();
  expect(api.syncLibrary).not.toHaveBeenCalled();
  await act(async () => { await result.current.sync(); });
  expect(result.current.busy).toBe(true);
  await act(async () => { await vi.advanceTimersByTimeAsync(1000); });
  expect(result.current.operation?.state).toBe('running');
  await act(async () => { await vi.advanceTimersByTimeAsync(1000); });
  expect(result.current.operation?.state).toBe('succeeded');
  expect(result.current.busy).toBe(false);
  expect(onCommitted).toHaveBeenCalledOnce();
  await act(async () => { await vi.advanceTimersByTimeAsync(5000); });
  expect(api.getLibraryOperation).toHaveBeenCalledTimes(2);
  expect(onCommitted).toHaveBeenCalledOnce();
});

it('PollingNeverOverlapsAndRepeatedClicksDoNotDuplicateSync', async () => {
  const pending = deferred<LibraryOperation>();
  vi.mocked(api.getLibraryOperation).mockReturnValue(pending.promise);
  const { result } = await mount();
  await act(async () => { await Promise.all([result.current.sync(), result.current.sync()]); });
  expect(api.syncLibrary).toHaveBeenCalledOnce();
  await act(async () => { await vi.advanceTimersByTimeAsync(5000); });
  expect(api.getLibraryOperation).toHaveBeenCalledOnce();
  await act(async () => { pending.resolve({ ...operation, state: 'running' }); });
  await act(async () => { await vi.advanceTimersByTimeAsync(999); });
  expect(api.getLibraryOperation).toHaveBeenCalledOnce();
});

it('UnmountAbortsAndStopsPolling', async () => {
  const pending = deferred<LibraryOperation>();
  vi.mocked(api.getLibraryOperation).mockReturnValue(pending.promise);
  const { result, unmount, onCommitted } = await mount();
  await act(async () => { await result.current.sync(); await vi.advanceTimersByTimeAsync(1000); });
  const signal = vi.mocked(api.getLibraryOperation).mock.calls[0][1];
  unmount();
  expect(signal?.aborted).toBe(true);
  await act(async () => { pending.resolve({ ...operation, state: 'succeeded' }); await vi.advanceTimersByTimeAsync(5000); });
  expect(onCommitted).not.toHaveBeenCalled();
  expect(api.getLibraryOperation).toHaveBeenCalledOnce();
});

it('AccountSwitchIgnoresOldCompletion', async () => {
  const pending = deferred<LibraryOperation>();
  vi.mocked(api.syncLibrary).mockReturnValue(pending.promise);
  const { result, rerender, onCommitted } = await mount();
  let sync!: Promise<void>;
  act(() => { sync = result.current.sync(); });
  rerender({ id: 'bob' });
  await act(async () => { pending.resolve({ ...operation, state: 'succeeded' }); await sync; await vi.advanceTimersByTimeAsync(3000); });
  expect(result.current.status?.accountId).toBe('bob');
  expect(result.current.operation).toBeNull();
  expect(result.current.busy).toBe(false);
  expect(onCommitted).not.toHaveBeenCalled();
  expect(api.getLibraryOperation).not.toHaveBeenCalled();
});

it('ApiSessionRotationIgnoresOldResults', async () => {
  const pending = deferred<LibraryOperation>();
  vi.mocked(api.getLibraryOperation).mockReturnValue(pending.promise);
  const { result, onCommitted } = await mount();
  await act(async () => { await result.current.sync(); await vi.advanceTimersByTimeAsync(1000); });
  const signal = vi.mocked(api.getLibraryOperation).mock.calls[0][1];
  act(() => { apiSession.connect('BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBA'); });
  expect(signal?.aborted).toBe(true);
  await act(async () => { pending.resolve({ ...operation, state: 'succeeded' }); await vi.advanceTimersByTimeAsync(5000); });
  expect(result.current.operation).toBeNull();
  expect(onCommitted).not.toHaveBeenCalled();
  expect(api.getLibraryOperation).toHaveBeenCalledOnce();
});

it('StrictModeDoesNotDuplicateSync', async () => {
  const onCommitted = vi.fn().mockResolvedValue(undefined);
  const { result, rerender } = renderHook(({ id }) => useLibrarySync(id, onCommitted), { initialProps: { id: 'alice' }, wrapper: ({ children }) => <React.StrictMode>{children}</React.StrictMode> });
  await act(async () => {});
  expect(api.syncLibrary).not.toHaveBeenCalled();
  rerender({ id: 'bob' });
  await act(async () => {});
  expect(api.syncLibrary).not.toHaveBeenCalled();
  await act(async () => { await result.current.sync(); });
  expect(api.syncLibrary).toHaveBeenCalledOnce();
});

it.each(['failed', 'cancelled'] as const)('terminal %s stops polling without committed refresh', async state => {
  vi.mocked(api.getLibraryOperation).mockResolvedValue({ ...operation, state, failureCode: 'provider_unavailable' });
  const { result, onCommitted } = await mount();
  await act(async () => { await result.current.sync(); await vi.advanceTimersByTimeAsync(1000); });
  expect(result.current.busy).toBe(false);
  expect(result.current.error).toMatch(/cached library/i);
  expect(onCommitted).not.toHaveBeenCalled();
  await act(async () => { await vi.advanceTimersByTimeAsync(5000); });
  expect(api.getLibraryOperation).toHaveBeenCalledOnce();
});

it('DisconnectCancelsOldCompletionAndRefreshesCachedProjection', async () => {
  const pending = deferred<LibraryOperation>();
  vi.mocked(api.getLibraryOperation).mockReturnValue(pending.promise);
  const { result, onCommitted } = await mount();
  await act(async () => { await result.current.sync(); await vi.advanceTimersByTimeAsync(1000); });
  const signal = vi.mocked(api.getLibraryOperation).mock.calls[0][1];
  await act(async () => { await result.current.disconnect(); });
  expect(signal?.aborted).toBe(true);
  await act(async () => { pending.resolve({ ...operation, state: 'succeeded' }); await vi.advanceTimersByTimeAsync(5000); });
  expect(onCommitted).toHaveBeenCalledOnce();
  expect(api.getLibraryOperation).toHaveBeenCalledOnce();
});

it('UnsupportedStatusCannotStartSync', async () => {
  vi.mocked(api.getLibraryStatus).mockResolvedValue({ providers: [], accounts: [{ ...connected, source: 'provider_unavailable', canSync: false }], warningCode: null });
  const { result } = await mount();
  await act(async () => { await result.current.sync(); });
  expect(result.current.busy).toBe(false);
  expect(api.syncLibrary).not.toHaveBeenCalled();
});

it('PollingErrorStopsAndPreservesCachedStatus', async () => {
  vi.mocked(api.getLibraryOperation).mockRejectedValue(new Error('Synthetic transport failure'));
  const { result, onCommitted } = await mount();
  await act(async () => { await result.current.sync(); await vi.advanceTimersByTimeAsync(1000); });
  expect(result.current.error).toMatch(/Refresh failed.*cached library/);
  expect(result.current.status?.lastSuccessAt).toBe('2026-10-05T10:00:00Z');
  expect(result.current.busy).toBe(false);
  expect(onCommitted).not.toHaveBeenCalled();
});
