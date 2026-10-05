import { useState, useEffect, useCallback, useRef, useSyncExternalStore } from 'react';
import type { Game, Account, SystemInfo } from '../types';
import { api } from '../api/client';
import { apiSession } from '../api/session';

export function useGames() {
  const session = useSyncExternalStore(apiSession.subscribe, apiSession.getSnapshot);
  const [games, setGames] = useState<Game[]>([]);
  const [accounts, setAccounts] = useState<Account[]>([]);
  const [systemInfo, setSystemInfo] = useState<SystemInfo | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [swappingAccountId, setSwappingAccountId] = useState<string | null>(null);
  const lifetime = useRef<{ generation: number; active: boolean; requests: Map<string, AbortController> } | null>(null);
  const begin = useCallback((key: string) => {
    const owner = lifetime.current;
    if (!owner?.active || !apiSession.getSnapshot().connected || owner.generation !== apiSession.getSnapshot().generation) return null;
    owner.requests.get(key)?.abort();
    const controller = new AbortController();
    owner.requests.set(key, controller);
    const current = () => owner.active && lifetime.current === owner && !controller.signal.aborted && owner.generation === apiSession.getSnapshot().generation && apiSession.getSnapshot().connected;
    return { controller, current };
  }, []);

  const fetchGames = useCallback(async (rescan = false, scan = false) => {
    const request = begin('games');
    if (!request) return;
    try {
      setLoading(true);
      setError(null);
      const data = scan ? await api.scanGames(request.controller.signal) : await api.getGames(rescan, request.controller.signal);
      if (request.current()) setGames(data);
    } catch {
      if (request.current()) setError('Refresh failed - showing cached library');
    } finally {
      if (request.current()) setLoading(false);
    }
  }, [begin]);

  const fetchAccounts = useCallback(async () => {
    const request = begin('accounts');
    if (!request) return;
    try {
      const data = await api.getLibraryAccounts(request.controller.signal);
      if (request.current()) setAccounts(data);
    } catch {
      if (request.current()) setError('Account profiles unavailable - showing cached library');
    }
  }, [begin]);

  const fetchSystemInfo = useCallback(async () => {
    const request = begin('system');
    if (!request) return;
    try {
      const info = await api.getSystemInfo(request.controller.signal);
      if (request.current()) setSystemInfo(info);
    } catch {
      // Optional fallback
    }
  }, [begin]);

  const rescan = useCallback(async () => {
    await fetchGames(false, true);
    await fetchAccounts();
  }, [fetchGames, fetchAccounts]);

  const hotSwap = useCallback(async (accountId: string) => {
    const request = begin('swap');
    if (!request) return false;
    try {
      setSwappingAccountId(accountId);
      await api.swapAccount(accountId);
      if (!request.current()) return false;
      await fetchAccounts();
      return request.current();
    } catch {
      if (request.current()) setError('Failed to swap account');
      return false;
    } finally {
      if (request.current()) setSwappingAccountId(null);
    }
  }, [begin, fetchAccounts]);

  useEffect(() => {
    const owner = { generation: session.generation, active: true, requests: new Map<string, AbortController>() };
    lifetime.current = owner;
    setGames([]); setAccounts([]); setSystemInfo(null); setError(null); setSwappingAccountId(null);
    if (session.connected) { void fetchGames(); void fetchAccounts(); void fetchSystemInfo(); }
    else setLoading(false);
    return () => { owner.active = false; owner.requests.forEach(controller => controller.abort()); };
  }, [session.generation, session.connected, fetchGames, fetchAccounts, fetchSystemInfo]);

  return {
    games,
    accounts,
    systemInfo,
    loading,
    error,
    swappingAccountId,
    rescan,
    refetch: fetchGames,
    refreshAccounts: fetchAccounts,
    hotSwap,
  };
}
