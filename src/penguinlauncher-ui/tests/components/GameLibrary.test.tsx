import React from 'react';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { GameLibrary } from '../../src/components/GameLibrary';
import { useGames } from '../../src/hooks/useGames';
import { useLibrarySync } from '../../src/hooks/useLibrarySync';
import { api } from '../../src/api/client';
import type { Account, Game } from '../../src/types';

// The hook loads local/vendor state and the API launches real processes. Keep the
// library and every child component real; replace only these external boundaries.
vi.mock('../../src/hooks/useGames');
vi.mock('../../src/hooks/useLibrarySync');

const alice: Account = { id: 'alice', displayName: 'Alice', platform: 'Steam', platformUserId: 'synthetic-a', isActive: true, sessionBackupPath: null, lastLogin: null };
const bob: Account = { ...alice, id: 'bob', displayName: 'Bob', platformUserId: 'synthetic-b', isActive: false };
const membership = (accountId: string, canAutoSelect = true) => ({ accountId, evidence: 'AuthenticatedLibrary' as const, observedAt: '2026-10-05T10:00:00Z', isStale: !canAutoSelect, canAutoSelect });
const alpha: Game = { id: 'alpha', name: 'Alpha', platform: 'Steam', platformGameId: '100', installPath: 'C:/Synthetic/Alpha', launchUri: null, coverImageUrl: null, backgroundImageUrl: null, associatedAccountIds: ['alice'], isInstalled: true, installationStatus: 'Installed', memberships: [membership('alice')], canPlay: true, canInstall: false };
const beta: Game = { ...alpha, id: 'beta', name: 'Beta', platform: 'LinuxNative', platformGameId: '200', installPath: '', associatedAccountIds: [], isInstalled: false, installationStatus: 'NotInstalled', memberships: [], canPlay: false, canInstall: false };
let state: ReturnType<typeof useGames>;
const titles = () => screen.queryAllByRole('heading', { level: 3 }).filter(h => ['Alpha', 'Beta'].includes(h.textContent ?? ''));

beforeEach(() => {
  state = { games: [alpha, beta], accounts: [alice, bob], systemInfo: null, loading: false, error: null, swappingAccountId: null, rescan: vi.fn().mockResolvedValue(undefined), refetch: vi.fn().mockResolvedValue(undefined), refreshAccounts: vi.fn().mockResolvedValue(undefined), hotSwap: vi.fn().mockResolvedValue(true) };
  vi.mocked(useGames).mockImplementation(() => state);
  vi.mocked(useLibrarySync).mockReturnValue({ status: null, operation: null, busy: false, error: null, sync: vi.fn().mockResolvedValue(undefined), disconnect: vi.fn().mockResolvedValue(undefined), refreshStatus: vi.fn().mockResolvedValue(undefined) });
  vi.spyOn(api, 'preflight').mockResolvedValue({ hasConflict: false });
  vi.spyOn(api, 'launch').mockResolvedValue({ success: true, message: 'Synthetic launch', accountSwapped: false });
});

describe('library characterization', () => {
  it.each([
    ['direct', 'resolve'], ['direct', 'reject'], ['conflict', 'resolve'], ['conflict', 'reject'],
  ])('UnmountedPending%sLaunch%sHasNoToastTimerOrAccountRefresh', async (path, outcome) => {
    vi.useFakeTimers();
    let resolve!: (result: Awaited<ReturnType<typeof api.launch>>) => void;
    let reject!: (error: Error) => void;
    const pending = new Promise<Awaited<ReturnType<typeof api.launch>>>((done, fail) => { resolve = done; reject = fail; });
    vi.mocked(api.launch).mockReturnValue(pending);
    if (path === 'conflict') state.games = [{ ...alpha, memberships: [membership('alice'), membership('bob')], associatedAccountIds: ['alice', 'bob'] }];
    const view = render(<React.StrictMode><GameLibrary /></React.StrictMode>);
    await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Play' })); });
    if (path === 'conflict') await act(async () => {
      fireEvent.click(within(screen.getByRole('dialog', { name: 'Account Conflict Resolution' })).getByRole('button', { name: 'Switch & Play' }));
    });
    expect(api.launch).toHaveBeenCalledExactlyOnceWith({ gameId: 'alpha', accountId: path === 'conflict' ? 'bob' : undefined });
    view.unmount();
    // Drain the real dialog's focus-restoration timers before observing the
    // separate pending launch continuation.
    await act(async () => { await vi.runOnlyPendingTimersAsync(); });
    expect(vi.getTimerCount()).toBe(0);
    await act(async () => {
      if (outcome === 'resolve') resolve({ success: true, message: 'Synthetic launch', accountSwapped: false });
      else reject(new Error('Synthetic late failure'));
    });
    expect(state.refreshAccounts).not.toHaveBeenCalled();
    expect(vi.getTimerCount()).toBe(0);
  });

  it('ReplacementToastKeepsItsOwn4500MillisecondDuration', async () => {
    vi.useFakeTimers();
    render(<GameLibrary />);
    await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Play' })); });
    expect(screen.getByText('Successfully launched Alpha!')).toBeInTheDocument();
    await act(async () => { vi.advanceTimersByTime(4000); });
    await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Play' })); });
    await act(async () => { vi.advanceTimersByTime(500); });
    expect(screen.getByText('Successfully launched Alpha!')).toBeInTheDocument();
    await act(async () => { vi.advanceTimersByTime(4000); });
    expect(screen.queryByText('Successfully launched Alpha!')).not.toBeInTheDocument();
  });

  it('UnmountClearsTheOwnedToastTimeout', async () => {
    vi.useFakeTimers();
    const view = render(<GameLibrary />);
    await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Play' })); });
    expect(screen.getByText('Successfully launched Alpha!')).toBeInTheDocument();
    view.unmount();
    expect(vi.getTimerCount()).toBe(0);
    await act(async () => { vi.advanceTimersByTime(5000); });
  });

  it('AccountStatusAndFailedRefreshKeepTitlesAndNavigationUsable', () => {
    vi.mocked(useLibrarySync).mockReturnValue({ status: { accountId: 'alice', source: 'refresh_failed', canSync: false, lastAttemptAt: '2026-10-05T10:00:00Z', lastSuccessAt: '2026-10-04T10:00:00Z', failureCode: 'provider_unavailable' }, operation: null, busy: false, error: 'Refresh failed - showing cached library', sync: vi.fn().mockResolvedValue(undefined), disconnect: vi.fn().mockResolvedValue(undefined), refreshStatus: vi.fn().mockResolvedValue(undefined) });
    render(<GameLibrary />);
    expect(screen.getByRole('alert')).toHaveTextContent('showing cached library');
    expect(titles()).toHaveLength(2);
    fireEvent.click(screen.getByRole('button', { name: /Alice.*Steam/ }));
    expect(titles()).toHaveLength(1);
    fireEvent.click(screen.getByRole('button', { name: 'List View' }));
    expect(screen.getByRole('heading', { name: 'Alpha', level: 4 })).toBeInTheDocument();
  });

  it('UnknownOwnerNotCountedForSamePlatformAccount', () => {
    state.games = [{ ...alpha, associatedAccountIds: [], memberships: [] }];
    render(<GameLibrary />);
    const account = screen.getByRole('button', { name: /Alice.*Steam/ });
    expect(account).toHaveTextContent(/0$/);
    fireEvent.click(account);
    expect(titles()).toHaveLength(0);
    expect(screen.getByText(/No verified membership/)).toBeInTheDocument();
  });

  it('UnknownInstallationAppearsOnlyInAll', () => {
    state.games = [{ ...alpha, isInstalled: false, installationStatus: 'Unknown', canPlay: false, canInstall: false }];
    render(<GameLibrary />);
    expect(titles()).toHaveLength(1);
    expect(screen.getByRole('button', { name: /^Not installed/ })).toHaveTextContent(/0$/);
    fireEvent.click(screen.getByRole('button', { name: /^Not installed/ }));
    expect(titles()).toHaveLength(0);
    fireEvent.click(screen.getByRole('button', { name: /^Installed/ }));
    expect(titles()).toHaveLength(0);
  });

  it('DisconnectedCachedOwnerIsExplicitNotAutomaticCandidate', async () => {
    state.games = [{ ...alpha, memberships: [membership('alice', false), membership('bob', false)] }];
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: 'Play' }));
    await waitFor(() => expect(api.launch).toHaveBeenCalledExactlyOnceWith({ gameId: 'alpha', accountId: undefined }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('rescans through the hook and keeps an empty library understandable', () => {
    state.games = [];
    render(<GameLibrary />);
    expect(screen.getByText('No games detected')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Rescan' }));
    expect(state.rescan).toHaveBeenCalledTimes(1);
  });

  it('sorts descending and keeps the chosen density when changing view', () => {
    render(<GameLibrary />);
    fireEvent.keyDown(screen.getByRole('button', { name: 'Display settings' }), { key: 'Enter' });
    fireEvent.click(screen.getByRole('menuitemradio', { name: 'Name (Z - A)' }));
    expect(titles().map(h => h.textContent)).toEqual(['Beta', 'Alpha']);
    fireEvent.keyDown(screen.getByRole('button', { name: 'Display settings' }), { key: 'Enter' });
    fireEvent.click(screen.getByRole('menuitemradio', { name: 'Compact' }));
    fireEvent.click(screen.getByRole('button', { name: 'List View' }));
    fireEvent.click(screen.getByRole('button', { name: 'Grid View' }));
    fireEvent.keyDown(screen.getByRole('button', { name: 'Display settings' }), { key: 'Enter' });
    expect(screen.getByRole('menuitemradio', { name: 'Compact' })).toHaveAttribute('aria-checked', 'true');
  });

  it('searches by title, app ID, and path without duplicate cards', () => {
    state.games.push({ ...alpha });
    render(<GameLibrary />);
    expect(titles()).toHaveLength(2);
    const search = screen.getByRole('textbox');
    for (const query of ['Alpha', '100', 'Synthetic/Alpha']) {
      fireEvent.change(search, { target: { value: query } });
      expect(titles().map(h => h.textContent)).toEqual(['Alpha']);
    }
    fireEvent.change(search, { target: { value: 'missing' } });
    expect(screen.getByText('No games detected')).toBeInTheDocument();
  });

  it('filters installation state and retains Linux-native navigation', () => {
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: /^Installed/ }));
    expect(titles().map(h => h.textContent)).toEqual(['Alpha']);
    fireEvent.click(screen.getByRole('button', { name: /^Not installed/ }));
    expect(titles().map(h => h.textContent)).toEqual(['Beta']);
    fireEvent.click(screen.getByRole('button', { name: /^All \d/ }));
    fireEvent.click(screen.getByRole('button', { name: /^Linux Native/ }));
    expect(titles().map(h => h.textContent)).toEqual(['Beta']);
  });

  it('toggles list and grid while retaining titles and actions', () => {
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: 'List View' }));
    expect(screen.getByText('Title & Directory')).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Beta', level: 4 })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Grid View' }));
    expect(titles()).toHaveLength(2);
  });

  it('targets the selected standby account and skips automatic preflight', async () => {
    state.games = [{ ...alpha, associatedAccountIds: ['alice', 'BOB'], memberships: [membership('alice'), membership('bob')] }];
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: /Bob.*Steam/ }));
    expect(screen.getByText(/automatically hot-swap/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Play' }));
    await waitFor(() => expect(api.launch).toHaveBeenCalledExactlyOnceWith({ gameId: 'alpha', accountId: 'bob' }));
    expect(api.preflight).not.toHaveBeenCalled();
  });

  it('asks for a profile before launching a multi-owner title', async () => {
    state.games = [{ ...alpha, associatedAccountIds: ['alice', 'bob'], memberships: [membership('alice'), membership('bob')] }];
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: 'Play' }));
    const dialog = within(screen.getByRole('dialog', { name: 'Account Conflict Resolution' }));
    expect(api.launch).not.toHaveBeenCalled();
    fireEvent.click(dialog.getByRole('button', { name: 'Switch & Play' }));
    await waitFor(() => expect(api.launch).toHaveBeenCalledExactlyOnceWith({ gameId: 'alpha', accountId: 'bob' }));
  });

  it('honors a server preflight conflict before a launch', async () => {
    vi.mocked(api.preflight).mockResolvedValue({ hasConflict: true, conflict: { gameId: 'alpha', gameName: 'Alpha', availableAccounts: [alice, bob] } });
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: 'Play' }));
    expect(await screen.findByRole('dialog', { name: 'Account Conflict Resolution' })).toBeInTheDocument();
    expect(api.launch).not.toHaveBeenCalled();
  });

  it('shows initial loading and disables rescan during a scan', () => {
    state.games = [];
    state.loading = true;
    render(<GameLibrary />);
    expect(screen.getByText('Scanning Game Repositories...')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Scanning...' })).toBeDisabled();
  });

  it('retains cached games and the scan error', () => {
    state.error = 'Synthetic scan unavailable';
    render(<GameLibrary />);
    expect(screen.getByText('Synthetic scan unavailable')).toBeInTheDocument();
    expect(titles()).toHaveLength(2);
  });

  it('paginates 80 then 180 then all and resets on search', () => {
    state.accounts = [];
    state.games = Array.from({ length: 185 }, (_, i) => ({ ...alpha, id: `game-${i}`, name: `Game ${String(i).padStart(3, '0')}`, associatedAccountIds: [] }));
    render(<GameLibrary />);
    expect(screen.getAllByRole('heading', { level: 3 })).toHaveLength(80);
    fireEvent.click(screen.getByRole('button', { name: 'Load More Titles (+100)' }));
    expect(screen.getAllByRole('heading', { level: 3 })).toHaveLength(180);
    fireEvent.click(screen.getByRole('button', { name: 'Show All (185)' }));
    expect(screen.getAllByRole('heading', { level: 3 })).toHaveLength(185);
    fireEvent.change(screen.getByRole('textbox'), { target: { value: 'Game' } });
    expect(screen.getAllByRole('heading', { level: 3 })).toHaveLength(80);
  });
});

describe('artwork-led library', () => {
  // Catch controlled details dismissal losing the user's place in the library.
  it.each([
    ['grid', 'body', 'Escape'], ['grid', 'body', 'Close'],
    ['grid', 'Details', 'Escape'], ['grid', 'Details', 'Close'],
    ['list', 'body', 'Escape'], ['list', 'body', 'Close'],
    ['list', 'Details', 'Escape'], ['list', 'Details', 'Close'],
  ])('%s %s restores initiating focus after %s', async (mode, action, dismissal) => {
    render(<GameLibrary />);
    if (mode === 'list') fireEvent.click(screen.getByRole('button', { name: 'List View' }));
    const body = screen.getByRole('button', { name: 'Open details for Alpha' });
    const origin = action === 'body' ? body : within(body.closest('article')!).getByRole('button', { name: 'Details' });
    origin.focus();
    fireEvent.keyDown(origin, { key: 'Enter' });
    // jsdom does not synthesize native button clicks from keyboard events.
    if (action === 'Details') fireEvent.click(origin);
    const dialog = screen.getByRole('dialog', { name: 'Alpha' });
    expect(dialog).toContainElement(document.activeElement as HTMLElement);
    if (dismissal === 'Escape') fireEvent.keyDown(document.activeElement!, { key: 'Escape' });
    else fireEvent.click(within(dialog).getAllByRole('button', { name: 'Close' })[0]);
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    await waitFor(() => expect(origin).toHaveFocus());
    expect(api.launch).not.toHaveBeenCalled();
  });

  it('list installation metadata opens existing details without launching', () => {
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: 'List View' }));
    fireEvent.click(within(screen.getByRole('main')).getByText('Installed'));
    expect(screen.getByRole('dialog', { name: 'Alpha' })).toBeInTheDocument();
    expect(api.launch).not.toHaveBeenCalled();
  });

  it('uses three comfortable standard columns at desktop widths', () => {
    render(<GameLibrary />);
    const grid = screen.getByRole('heading', { name: 'Alpha', level: 3 }).closest('article')?.parentElement;
    expect(grid).toHaveClass('lg:grid-cols-3');
  });

  it('keeps compact density meaningfully denser at desktop widths', () => {
    render(<GameLibrary />);
    fireEvent.keyDown(screen.getByRole('button', { name: 'Display settings' }), { key: 'Enter' });
    fireEvent.click(screen.getByRole('menuitemradio', { name: 'Compact' }));
    const grid = screen.getByRole('heading', { name: 'Alpha', level: 3 }).closest('article')?.parentElement;
    expect(grid).toHaveClass('lg:grid-cols-4');
  });

  it('announces a failed launch without opening details', async () => {
    vi.mocked(api.launch).mockResolvedValue({ success: false, message: 'Synthetic launch rejected', accountSwapped: false });
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: 'Play' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Synthetic launch rejected');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('shows a library heading and useful count without spotlight', () => {
    render(<GameLibrary />);
    expect(screen.getByRole('heading', { name: 'All games' })).toBeInTheDocument();
    expect(within(screen.getByRole('main')).getByText('2 games')).toBeInTheDocument();
    expect(screen.queryByText('Spotlight Title')).not.toBeInTheDocument();
  });

  it.each(['grid', 'list'])('%s body opens details without launching', mode => {
    render(<GameLibrary />);
    if (mode === 'list') fireEvent.click(screen.getByRole('button', { name: 'List View' }));
    fireEvent.click(screen.getByRole('heading', { name: 'Alpha', level: mode === 'list' ? 4 : 3 }));
    expect(screen.getByRole('dialog', { name: 'Alpha' })).toBeInTheDocument();
    expect(api.launch).not.toHaveBeenCalled();
  });

  it('reports cached errors as alerts', () => {
    state.error = 'Synthetic scan unavailable';
    render(<GameLibrary />);
    expect(screen.getByRole('alert')).toHaveTextContent('Synthetic scan unavailable');
  });

  it('disables the selected session switch during hot swap', () => {
    state.swappingAccountId = 'bob';
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: /Bob.*Steam/ }));
    expect(screen.getByRole('button', { name: /Switch.*Session|Switching/ })).toBeDisabled();
  });
});
