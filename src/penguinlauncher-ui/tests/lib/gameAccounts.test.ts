import { describe, expect, it } from 'vitest';
import { createAccountIndex, getGameAccounts } from '../../src/lib/gameAccounts';
import type { Account } from '../../src/types';

const alice: Account = { id: 'alice', displayName: 'Alice', platform: 'Steam', platformUserId: 'synthetic-a', isActive: true, sessionBackupPath: null, lastLogin: null };
const bob: Account = { ...alice, id: 'bob', displayName: 'Bob', isActive: false };

// Characterize the pure resolver already exercised by regression-first UI tests.
describe('game account ownership resolver', () => {
  it('returns canonical owners once in account order without changing source IDs', () => {
    const duplicate = { ...alice, id: 'ALICE', displayName: 'Duplicate Alice' };
    const rogue: Account = { ...bob, id: 'rogue', platform: 'Epic' };
    const accounts = Object.freeze([alice, duplicate, bob, rogue]);
    const ids = ['BOB', 'ALICE', 'alice', 'unknown', 'rogue'];
    const game = { platform: 'Steam' as const, associatedAccountIds: ids };
    expect(getGameAccounts(game, createAccountIndex(accounts))).toEqual([alice, bob]);
    expect(ids).toEqual(['BOB', 'ALICE', 'alice', 'unknown', 'rogue']);
    expect(accounts).toEqual([alice, duplicate, bob, rogue]);
  });

  it('does not infer same-platform owners for empty or entirely stale associations', () => {
    const index = createAccountIndex([alice, bob]);
    for (const associatedAccountIds of [[], ['removed']]) {
      expect(getGameAccounts({ platform: 'Steam', associatedAccountIds }, index)).toEqual([]);
    }
  });

  it('scopes identical case-insensitive IDs to the game platform', () => {
    const epic: Account = { ...alice, id: 'ALICE', platform: 'Epic' };
    const index = createAccountIndex([alice, epic]);
    expect(getGameAccounts({ platform: 'Epic', associatedAccountIds: ['alice'] }, index)).toEqual([epic]);
    expect(getGameAccounts({ platform: 'Steam', associatedAccountIds: ['ALICE'] }, index)).toEqual([alice]);
  });

  it('does not repair IDs by trimming them', () => {
    expect(getGameAccounts({ platform: 'Steam', associatedAccountIds: [' alice', 'alice '] }, createAccountIndex([alice]))).toEqual([]);
  });
});
