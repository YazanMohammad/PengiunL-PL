import type { Account, Game, Platform } from '../types';

// Scope IDs to their launcher; preserve canonical account objects and UI order.
export type AccountIndex = ReadonlyMap<string, { account: Account; order: number }>;
const accountKey = (platform: Platform, id: string) => `${platform}:${id.toLowerCase()}`;

export function createAccountIndex(accounts: readonly Account[]): AccountIndex {
  const index = new Map<string, { account: Account; order: number }>();
  accounts.forEach((account, order) => {
    const key = accountKey(account.platform, account.id);
    if (!index.has(key)) index.set(key, { account, order });
  });
  return index;
}

// An empty or stale association is not evidence of ownership.
export function getGameAccounts(game: Pick<Game, 'platform' | 'associatedAccountIds'>, index: AccountIndex): Account[] {
  const owners = new Map<string, { account: Account; order: number }>();
  for (const id of game.associatedAccountIds) {
    const key = accountKey(game.platform, id);
    const owner = index.get(key);
    if (owner) owners.set(key, owner);
  }
  return [...owners.values()].sort((a, b) => a.order - b.order).map(owner => owner.account);
}
