import { describe, expect, it } from 'vitest';
import { ownsGame, getInstallationLabel, canAutomaticallySelect, getGameActionLabel } from '../../src/lib/library';
import type { Game } from '../../src/types';

const game: Game = { id: 'g', name: 'Synthetic', platform: 'Steam', installPath: '', launchUri: null, coverImageUrl: null, backgroundImageUrl: null, associatedAccountIds: ['legacy'], platformGameId: 'G', isInstalled: false, installationStatus: 'Unknown', memberships: [], canPlay: false, canInstall: false };
const observed = { accountId: 'alice', observedAt: '2026-10-05T10:00:00Z', isStale: true, canAutoSelect: false };
describe('library evidence', () => {
  it('legacy associations and inferred evidence never establish ownership', () => {
    expect(ownsGame(game, 'legacy')).toBe(false);
    expect(ownsGame({ ...game, memberships: [{ ...observed, evidence: 'Inferred', canAutoSelect: true }] }, 'alice')).toBe(false);
  });
  it.each(['AuthenticatedLibrary', 'LocalLibraryCache'] as const)('%s cached owner displays without automatic selection', evidence => {
    const cached = { ...game, memberships: [{ ...observed, evidence }] };
    expect(ownsGame(cached, 'ALICE')).toBe(true);
    expect(canAutomaticallySelect(cached, 'alice')).toBe(false);
    expect(canAutomaticallySelect({ ...cached, memberships: [{ ...observed, evidence, canAutoSelect: true }] }, 'alice')).toBe(true);
  });
  it.each([
    ['Unknown', false, false, 'Installation unknown', 'Unavailable'],
    ['Installed', true, false, 'Installed', 'Play'],
    ['Installed', false, false, 'Installed', 'Unavailable'],
    ['NotInstalled', false, true, 'Ready to Install', 'Install'],
    ['NotInstalled', false, false, 'Not installed', 'Unavailable'],
  ] as const)('%s uses installation evidence and action flags', (installationStatus, canPlay, canInstall, label, action) => {
    const projected = { ...game, installationStatus, canPlay, canInstall };
    expect(getInstallationLabel(projected)).toBe(label);
    expect(getGameActionLabel(projected)).toBe(action);
  });
});
