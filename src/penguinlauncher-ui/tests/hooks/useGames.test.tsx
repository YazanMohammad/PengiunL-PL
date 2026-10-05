import { act, renderHook, waitFor } from '@testing-library/react';
import { beforeEach, expect, it, vi } from 'vitest';
import { api } from '../../src/api/client';
import { apiSession } from '../../src/api/session';
import { useGames } from '../../src/hooks/useGames';
import type { Game } from '../../src/types';

const game: Game = { id: 'g', name: 'Cached title', platform: 'Steam', installPath: 'C:/Synthetic', launchUri: null, coverImageUrl: null, backgroundImageUrl: null, associatedAccountIds: [], platformGameId: 'g', isInstalled: true, installationStatus: 'Installed', memberships: [], canPlay: true, canInstall: false };
beforeEach(() => {
  apiSession.connect('AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA');
  vi.spyOn(api, 'getGames').mockResolvedValue([game]);
  vi.spyOn(api, 'getLibraryAccounts').mockResolvedValue([]);
  vi.spyOn(api, 'getAccounts').mockResolvedValue([]);
  vi.spyOn(api, 'getSystemInfo').mockResolvedValue({ os: 'Synthetic', isWindows: true, isLinux: false, machineName: 'synthetic', framework: 'Synthetic', architecture: 'x64' });
});
it('LibraryReadUsesPassiveAccountsOnly', async () => {
  const { result } = renderHook(useGames);
  await waitFor(() => expect(result.current.games).toHaveLength(1));
  expect(api.getLibraryAccounts).toHaveBeenCalledOnce();
  expect(api.getAccounts).not.toHaveBeenCalled();
});
it('FailedRefreshKeepsRenderedLibrary', async () => {
  const { result } = renderHook(useGames);
  await waitFor(() => expect(result.current.games).toHaveLength(1));
  vi.mocked(api.getGames).mockRejectedValue(new Error('Synthetic refresh unavailable'));
  await act(async () => { await result.current.refetch(); });
  expect(result.current.games[0].name).toBe('Cached title');
  expect(result.current.error).toMatch(/Refresh failed.*cached library/);
  expect(result.current.loading).toBe(false);
});
it('SessionRotationIgnoresLateGamesAndPassiveAccounts', async () => {
  let finishGames!: (games: Game[]) => void;
  let finishAccounts!: (accounts: []) => void;
  vi.mocked(api.getGames).mockImplementationOnce(() => new Promise(resolve => { finishGames = resolve; })).mockResolvedValue([]);
  vi.mocked(api.getLibraryAccounts).mockImplementationOnce(() => new Promise(resolve => { finishAccounts = resolve; })).mockResolvedValue([]);
  const { result } = renderHook(useGames);
  act(() => { apiSession.connect('BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBA'); });
  await act(async () => { finishGames([game]); finishAccounts([]); });
  expect(result.current.games).toEqual([]);
  expect(result.current.error).toBeNull();
});
it('LatestRefreshWinsAndUnmountAborts', async () => {
  let finish!: (games: Game[]) => void;
  vi.mocked(api.getGames).mockImplementationOnce(() => new Promise(resolve => { finish = resolve; })).mockResolvedValue([]);
  const { result, unmount } = renderHook(useGames);
  await act(async () => { await result.current.refetch(); finish([game]); });
  expect(result.current.games).toEqual([]);
  const signal = vi.mocked(api.getGames).mock.calls[1][1];
  unmount();
  expect(signal?.aborted).toBe(true);
});
