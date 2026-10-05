import { fireEvent, render, screen } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import { LibrarySyncStatus } from '../../src/components/LibrarySyncStatus';
import type { LibraryAccountStatus, LibrarySource } from '../../src/types';

const status: LibraryAccountStatus = { accountId: 'alice', source: 'cached', canSync: true, lastAttemptAt: null, lastSuccessAt: '2026-10-05T10:00:00Z', failureCode: null };
const state = () => ({ status, operation: null, busy: false, error: null, sync: vi.fn().mockResolvedValue(undefined), disconnect: vi.fn().mockResolvedValue(undefined), refreshStatus: vi.fn().mockResolvedValue(undefined) });
it('MissingStatusDoesNotInventLocalOnlyEvidence', () => {
  render(<LibrarySyncStatus state={{ ...state(), status: null }} />);
  expect(screen.getByRole('status')).toHaveTextContent('Select an account to view library status');
  expect(screen.queryByText(/ownership unverified/)).not.toBeInTheDocument();
});
it('ProviderUnavailableHasExplanationNotConnectButton', () => {
  render(<LibrarySyncStatus state={{ ...state(), status: { ...status, source: 'provider_unavailable', canSync: false } }} />);
  expect(screen.getByRole('status')).toHaveTextContent('Online provider unavailable');
  expect(screen.getByText(/Online connectors are not available/)).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: /Connect|Sign in/ })).not.toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Sync library' })).toBeDisabled();
});
it.each([
  ['local_only', 'Local only - ownership unverified'], ['cached', 'Cached library'], ['syncing', 'Syncing'],
  ['refresh_failed', 'Refresh failed - showing cached library'], ['disconnected', 'Disconnected - cached library'], ['provider_unavailable', 'Online provider unavailable'],
] as [LibrarySource, string][])('%s displays honest source and last success', (source, label) => {
  render(<LibrarySyncStatus state={{ ...state(), status: { ...status, source } }} />);
  expect(screen.getByRole('status')).toHaveTextContent(label);
  expect(screen.getByText(/Last successful sync/)).toBeInTheDocument();
  expect(document.querySelector('time')).toHaveAttribute('dateTime', '2026-10-05T10:00:00Z');
});
it('SyncStartsOnlyFromExplicitButtonAndBusyDisablesControls', () => {
  const controls = state();
  const { rerender } = render(<LibrarySyncStatus state={controls} />);
  expect(controls.sync).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Sync library' }));
  expect(controls.sync).toHaveBeenCalledOnce();
  rerender(<LibrarySyncStatus state={{ ...controls, busy: true }} />);
  expect(screen.getByRole('button', { name: 'Syncing' })).toBeDisabled();
  expect(screen.getByRole('button', { name: 'Disconnect library' })).toBeDisabled();
});
it('CachedErrorIsAccessibleAndDisconnectIsExplicit', () => {
  const controls = { ...state(), error: 'Refresh failed - showing cached library' };
  render(<LibrarySyncStatus state={controls} />);
  expect(screen.getByRole('alert')).toHaveTextContent('showing cached library');
  fireEvent.click(screen.getByRole('button', { name: 'Disconnect library' }));
  expect(controls.disconnect).toHaveBeenCalledOnce();
});
it('UnconnectedAccountHasNoUsableSync', () => {
  render(<LibrarySyncStatus state={{ ...state(), status: { ...status, source: 'local_only', canSync: false, lastSuccessAt: null } }} />);
  expect(screen.getByRole('button', { name: 'Sync library' })).toBeDisabled();
  expect(screen.queryByRole('button', { name: 'Disconnect library' })).not.toBeInTheDocument();
});

it('ConnectedLocalOnlyAccountCanStartItsFirstSyncWithoutSuccessTimestamp', () => {
  const controls = { ...state(), status: { ...status, source: 'local_only' as const, canSync: true, lastSuccessAt: null } };
  render(<LibrarySyncStatus state={controls} />);
  expect(screen.getByRole('status')).toHaveTextContent('Local only - ownership unverified');
  expect(screen.queryByText(/Last successful sync/)).not.toBeInTheDocument();
  expect(controls.sync).not.toHaveBeenCalled();
  expect(screen.getByRole('button', { name: 'Sync library' })).toBeEnabled();
  fireEvent.click(screen.getByRole('button', { name: 'Sync library' }));
  expect(controls.sync).toHaveBeenCalledOnce();
});
