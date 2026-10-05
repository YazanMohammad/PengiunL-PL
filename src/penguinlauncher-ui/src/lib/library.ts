import type { Account, Game } from '../types';

export function ownsGame(game: Game, accountId: string): boolean {
  return game.memberships.some(m => m.evidence !== 'Inferred' && m.accountId.toLowerCase() === accountId.toLowerCase());
}

export function canAutomaticallySelect(game: Game, accountId: string): boolean {
  return game.memberships.some(m => m.evidence !== 'Inferred' && m.canAutoSelect && m.accountId.toLowerCase() === accountId.toLowerCase());
}

export function getInstallationLabel(game: Game): string {
  if (game.installationStatus === 'Unknown') return 'Installation unknown';
  if (game.installationStatus === 'Installed') return 'Installed';
  return game.canInstall ? 'Ready to Install' : 'Not installed';
}

export function getGameActionLabel(game: Game): 'Play' | 'Install' | 'Unavailable' {
  if (game.installationStatus === 'Installed' && game.canPlay) return 'Play';
  if (game.installationStatus === 'NotInstalled' && game.canInstall) return 'Install';
  return 'Unavailable';
}

export function getOwningAccounts(game: Game, accounts: Account[]): Account[] {
  return accounts.filter(a => a.platform === game.platform && ownsGame(game, a.id));
}

export function getOwnershipLabel(game: Game, accounts: Account[]): string {
  const owners = getOwningAccounts(game, accounts);
  if (owners.length === 0) return 'Local only - ownership unverified';
  const stale = owners.some(a => game.memberships.some(m => m.evidence !== 'Inferred' && m.accountId.toLowerCase() === a.id.toLowerCase() && m.isStale));
  return `${stale ? 'Cached membership' : 'Library membership'}: ${owners.map(a => a.displayName).join(', ')}`;
}
