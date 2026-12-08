import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { GameLibrary } from '../../src/components/GameLibrary';
import { useGames } from '../../src/hooks/useGames';
import { api } from '../../src/api/client';
import { apiSession } from '../../src/api/session';
import type { Account, Game } from '../../src/types';

// The hook loads local/vendor state and the API launches real processes. Keep the
// library and every child component real; replace only these external boundaries.
vi.mock('../../src/hooks/useGames');

const alice: Account = { id: 'alice', displayName: 'Alice', platform: 'Steam', platformUserId: 'synthetic-a', isActive: true, sessionBackupPath: null, lastLogin: null };
const bob: Account = { ...alice, id: 'bob', displayName: 'Bob', platformUserId: 'synthetic-b', isActive: false };
const alpha: Game = { id: 'alpha', name: 'Alpha', platform: 'Steam', platformGameId: '100', installPath: 'C:/Synthetic/Alpha', launchUri: null, coverImageUrl: null, backgroundImageUrl: null, associatedAccountIds: ['alice'], isInstalled: true };
const beta: Game = { ...alpha, id: 'beta', name: 'Beta', platform: 'LinuxNative', platformGameId: '200', installPath: '', associatedAccountIds: [], isInstalled: false };
let state: ReturnType<typeof useGames>;
const titles = () => screen.queryAllByRole('heading', { level: 3 }).filter(h => ['Alpha', 'Beta'].includes(h.textContent ?? ''));

beforeEach(() => {
  state = { games: [alpha, beta], accounts: [alice, bob], systemInfo: null, loading: false, error: null, swappingAccountId: null, rescan: vi.fn().mockResolvedValue(undefined), refetch: vi.fn().mockResolvedValue(undefined), refreshAccounts: vi.fn().mockResolvedValue(undefined), hotSwap: vi.fn().mockResolvedValue(true) };
  vi.mocked(useGames).mockImplementation(() => state);
  vi.spyOn(api, 'preflight').mockResolvedValue({ hasConflict: false });
  vi.spyOn(api, 'launch').mockResolvedValue({ success: true, message: 'Synthetic launch', accountSwapped: false });
});

describe('library characterization', () => {
  it('refreshes games when a successful library mutation finishes after its dialog closes', async () => {
    apiSession.connect('AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA');
    let finish!: () => void;
    const pending = new Promise<void>(resolve => { finish = resolve; });
    vi.spyOn(api, 'getLibraryStatuses').mockResolvedValue([{ accountId: alice.id, platform: 'Steam', isLinked: true, lastSyncedAtUtc: null, gameCount: 1 }]);
    vi.spyOn(api, 'syncLibrary').mockReturnValue(pending);
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: 'Accounts' }));
    const origin = await screen.findByRole('button', { name: 'Sync library for Alice' });
    await waitFor(() => expect(origin).toBeEnabled());
    fireEvent.click(origin);
    fireEvent.click(await screen.findByRole('button', { name: 'Sync library' }));
    fireEvent.keyDown(document.activeElement!, { key: 'Escape' });
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Library for Alice' })).not.toBeInTheDocument());
    await act(async () => finish());
    await waitFor(() => expect(state.refetch).toHaveBeenCalledOnce());
    expect(state.rescan).not.toHaveBeenCalled();
  });

  it('refreshes linked library data without a vendor rescan', async () => {
    apiSession.connect('AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA');
    vi.spyOn(api, 'getLibraryStatuses').mockResolvedValue([{ accountId: alice.id, platform: 'Steam', isLinked: true, lastSyncedAtUtc: null, gameCount: 1 }]);
    vi.spyOn(api, 'syncLibrary').mockResolvedValue(undefined);
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: 'Accounts' }));
    const origin = await screen.findByRole('button', { name: 'Sync library for Alice' });
    await waitFor(() => expect(origin).toBeEnabled());
    fireEvent.click(origin);
    fireEvent.click(await screen.findByRole('button', { name: 'Sync library' }));
    await waitFor(() => expect(state.refetch).toHaveBeenCalledOnce());
    expect(state.rescan).not.toHaveBeenCalled();
    expect(state.hotSwap).not.toHaveBeenCalled();
  });

  it('isolates each profile library to its actual associated games', () => {
    state.games = [
      alpha,
      { ...alpha, id: 'bob-only', name: 'Bob Only', associatedAccountIds: ['bob'] },
      { ...alpha, id: 'shared', name: 'Shared', associatedAccountIds: ['alice', 'BOB'] },
      { ...alpha, id: 'unassociated', name: 'Unassociated', associatedAccountIds: [] },
    ];
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: /Bob.*Steam/ }));
    expect(screen.queryByRole('heading', { name: 'Unassociated' })).not.toBeInTheDocument();
    expect(screen.getAllByRole('heading', { level: 3 }).map(h => h.textContent)).toEqual(['Bob Only', 'Shared']);
    expect(screen.getByRole('button', { name: /Bob.*Steam/ })).toHaveTextContent('2');
    fireEvent.click(screen.getByRole('button', { name: /Alice.*Steam/ }));
    expect(screen.getAllByRole('heading', { level: 3 }).map(h => h.textContent)).toEqual(['Alpha', 'Shared']);
    expect(screen.getByRole('button', { name: /Alice.*Steam/ })).toHaveTextContent('2');
  });
  it('excludes cross-platform associations from profile libraries and counts', () => {
    state.games = [alpha, { ...beta, associatedAccountIds: ['ALICE'] }];
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: /Alice.*Steam/ }));
    expect(titles().map(h => h.textContent)).toEqual(['Alpha']);
    expect(screen.getByRole('button', { name: /Alice.*Steam/ })).toHaveTextContent('1');
  });

  it('refreshes the selected profile library when its account disappears', () => {
    const { rerender } = render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: /Alice.*Steam/ }));
    expect(titles().map(h => h.textContent)).toEqual(['Alpha']);
    state.accounts = [bob];
    rerender(<GameLibrary />);
    expect(titles()).toHaveLength(0);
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
    fireEvent.click(screen.getByRole('button', { name: /^Ready/ }));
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

  it('asks for a shared-title profile even with a selected standby account filter', async () => {
    state.games = [{ ...alpha, associatedAccountIds: ['alice', 'BOB'] }];
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: /Bob.*Steam/ }));
    expect(screen.getByText(/Shared titles ask you to choose a profile/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Play' }));
    const dialog = within(screen.getByRole('dialog', { name: 'Account Conflict Resolution' }));
    expect(dialog.getByText('Alice')).toBeInTheDocument();
    expect(dialog.getByText('Bob')).toBeInTheDocument();
    expect(api.launch).not.toHaveBeenCalled();
    expect(api.preflight).not.toHaveBeenCalled();
    fireEvent.click(dialog.getByRole('button', { name: 'Launch' }));
    await waitFor(() => expect(api.launch).toHaveBeenCalledExactlyOnceWith({ gameId: 'alpha', accountId: 'alice' }));
  });

  it('offers only distinct known same-platform owners in the shared-title chooser', () => {
    const rogue = { ...bob, id: 'rogue', displayName: 'Wrong Platform', platform: 'Epic' as const };
    state.accounts = [alice, { ...alice, id: 'ALICE', displayName: 'Duplicate Alice' }, bob, rogue];
    state.games = [{ ...alpha, associatedAccountIds: ['ALICE', 'alice', 'BOB', 'rogue', 'unknown'] }];
    render(<GameLibrary />);
    fireEvent.click(within(screen.getByRole('main')).getByRole('button', { name: 'Play' }));
    const dialog = within(screen.getByRole('dialog', { name: 'Account Conflict Resolution' }));
    expect(dialog.queryByText('Wrong Platform')).not.toBeInTheDocument();
    expect(dialog.queryByText('Duplicate Alice')).not.toBeInTheDocument();
    expect(dialog.getByText('Alice')).toBeInTheDocument();
    expect(dialog.getByText('Bob')).toBeInTheDocument();
    expect(dialog.getAllByRole('button').filter(button => button.textContent !== 'Close')).toHaveLength(2);
    expect(api.launch).not.toHaveBeenCalled();
  });

  it('refreshes an open chooser when an owning profile disappears', () => {
    state.games = [{ ...alpha, associatedAccountIds: ['alice', 'bob'] }];
    const { rerender } = render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: 'Play' }));
    expect(within(screen.getByRole('dialog')).getByText('Bob')).toBeInTheDocument();
    state.accounts = [alice];
    rerender(<GameLibrary />);
    expect(within(screen.getByRole('dialog')).queryByText('Bob')).not.toBeInTheDocument();
    expect(within(screen.getByRole('dialog')).getByText('Alice')).toBeInTheDocument();
    expect(api.launch).not.toHaveBeenCalled();
  });

  it('asks for a profile before installing a shared title in a filtered library', async () => {
    state.games = [{ ...alpha, isInstalled: false, associatedAccountIds: ['alice', 'bob'] }];
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: /Alice.*Steam/ }));
    fireEvent.click(screen.getByRole('button', { name: 'List View' }));
    fireEvent.click(screen.getByRole('button', { name: 'Install' }));
    const dialog = within(screen.getByRole('dialog', { name: 'Account Conflict Resolution' }));
    expect(api.launch).not.toHaveBeenCalled();
    fireEvent.click(dialog.getByRole('button', { name: 'Switch & Install' }));
    await waitFor(() => expect(api.launch).toHaveBeenCalledExactlyOnceWith({ gameId: 'alpha', accountId: 'bob' }));
  });

  it.each([true, false])('explicit details choice overrides the filter without another chooser (installed=%s)', async isInstalled => {
    state.games = [{ ...alpha, isInstalled, associatedAccountIds: ['ALICE', 'bob'] }];
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: /Bob.*Steam/ }));
    fireEvent.click(screen.getByRole('button', { name: 'Details' }));
    const details = within(screen.getByRole('dialog', { name: 'Alpha' }));
    fireEvent.click(details.getByRole('button', { name: isInstalled ? 'Launch' : 'Install' }));
    await waitFor(() => expect(api.launch).toHaveBeenCalledExactlyOnceWith({ gameId: 'alpha', accountId: 'alice' }));
    expect(api.preflight).not.toHaveBeenCalled();
    expect(screen.queryByRole('dialog', { name: 'Account Conflict Resolution' })).not.toBeInTheDocument();
  });

  it.each([true, false])('automatic details action still asks for a shared profile (installed=%s)', async isInstalled => {
    state.games = [{ ...alpha, isInstalled, associatedAccountIds: ['alice', 'bob'] }];
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: /Bob.*Steam/ }));
    fireEvent.click(screen.getByRole('button', { name: 'Details' }));
    const origin = within(screen.getByRole('dialog', { name: 'Alpha' })).getByRole('button', { name: isInstalled ? 'Auto-Launch Title' : 'Auto-Install Title' });
    origin.focus();
    fireEvent.click(origin);
    const chooser = screen.getByRole('dialog', { name: 'Account Conflict Resolution' });
    expect(chooser).toContainElement(document.activeElement as HTMLElement);
    expect(within(chooser).getByText('Alice')).toBeInTheDocument();
    expect(within(chooser).getByText('Bob')).toBeInTheDocument();
    expect(api.launch).not.toHaveBeenCalled();
    fireEvent.keyDown(document.activeElement!, { key: 'Escape' });
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Account Conflict Resolution' })).not.toBeInTheDocument());
    await waitFor(() => expect(origin).toHaveFocus());
    expect(api.launch).not.toHaveBeenCalled();
  });

  it('refreshes detail ownership when a scan replaces the game associations', () => {
    state.games = [{ ...alpha, associatedAccountIds: ['alice', 'bob'] }];
    const { rerender } = render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: 'Details' }));
    expect(within(screen.getByRole('dialog', { name: 'Alpha' })).getByText('Bob')).toBeInTheDocument();
    state.games = [{ ...alpha, associatedAccountIds: ['alice'] }];
    rerender(<GameLibrary />);
    const details = within(screen.getByRole('dialog', { name: 'Alpha' }));
    expect(details.queryByText('Bob')).not.toBeInTheDocument();
    expect(details.getByText('Owning User Profiles (1)')).toBeInTheDocument();
    expect(api.launch).not.toHaveBeenCalled();
  });

  it.each(['grid', 'list'])('%s shared chooser cancellation restores the initiating action focus', async mode => {
    state.games = [{ ...alpha, associatedAccountIds: ['alice', 'bob'] }];
    render(<GameLibrary />);
    if (mode === 'list') fireEvent.click(screen.getByRole('button', { name: 'List View' }));
    const origin = screen.getByRole('button', { name: 'Play' });
    origin.focus();
    fireEvent.click(origin);
    expect(screen.getByRole('dialog', { name: 'Account Conflict Resolution' })).toContainElement(document.activeElement as HTMLElement);
    fireEvent.keyDown(document.activeElement!, { key: 'Escape' });
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    await waitFor(() => expect(origin).toHaveFocus());
    expect(api.launch).not.toHaveBeenCalled();
  });

  it('asks for a profile before launching a multi-owner title', async () => {
    state.games = [{ ...alpha, associatedAccountIds: ['alice', 'bob'] }];
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: 'Play' }));
    const dialog = within(screen.getByRole('dialog', { name: 'Account Conflict Resolution' }));
    expect(api.launch).not.toHaveBeenCalled();
    fireEvent.click(dialog.getByRole('button', { name: 'Switch & Play' }));
    await waitFor(() => expect(api.launch).toHaveBeenCalledExactlyOnceWith({ gameId: 'alpha', accountId: 'bob' }));
  });

  it('removes stale and non-owning candidates from a server preflight chooser', async () => {
    const unknown = { ...bob, id: 'unknown', displayName: 'Removed User' };
    vi.mocked(api.preflight).mockResolvedValue({ hasConflict: true, conflict: { gameId: 'alpha', gameName: 'Alpha', availableAccounts: [alice, bob, unknown] } });
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: 'Play' }));
    const dialog = within(await screen.findByRole('dialog', { name: 'Account Conflict Resolution' }));
    expect(dialog.queryByText('Removed User')).not.toBeInTheDocument();
    expect(dialog.queryByText('Bob')).not.toBeInTheDocument();
    expect(dialog.getByText('Alice')).toBeInTheDocument();
    expect(api.launch).not.toHaveBeenCalled();
  });

  it('explains an unavailable preflight profile without offering stale launch actions', async () => {
    state.games = [{ ...alpha, associatedAccountIds: ['removed'] }];
    const removed = { ...bob, id: 'removed', displayName: 'Removed User' };
    vi.mocked(api.preflight).mockResolvedValue({ hasConflict: true, conflict: { gameId: 'alpha', gameName: 'Alpha', availableAccounts: [removed] } });
    render(<GameLibrary />);
    fireEvent.click(screen.getByRole('button', { name: 'Play' }));
    const dialog = within(await screen.findByRole('dialog', { name: 'Account Conflict Resolution' }));
    expect(dialog.getByRole('alert')).toHaveTextContent('Ownership not detected');
    expect(dialog.queryByText(/Multiple launcher profiles own/)).not.toBeInTheDocument();
    expect(dialog.queryByText('Removed User')).not.toBeInTheDocument();
    expect(dialog.queryByRole('button', { name: /Launch|Switch/ })).not.toBeInTheDocument();
    expect(api.launch).not.toHaveBeenCalled();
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
