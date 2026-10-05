import { useCallback, useEffect, useRef, useState, useSyncExternalStore } from 'react';
import type { LibraryAccountStatus, LibraryOperation } from '../types';
import { api } from '../api/client';
import { apiSession } from '../api/session';

const refreshFailure = 'Refresh failed - showing cached library';
type Scope = { accountId: string | null; generation: number; active: boolean; busy: boolean; controller: AbortController | null; statusController: AbortController | null; timer: ReturnType<typeof setTimeout> | null; status: LibraryAccountStatus | null };
type State = { status: LibraryAccountStatus | null; operation: LibraryOperation | null; busy: boolean; error: string | null };
const empty: State = { status: null, operation: null, busy: false, error: null };

export function useLibrarySync(accountId: string | null, onCommitted: () => Promise<void>) {
  const session = useSyncExternalStore(apiSession.subscribe, apiSession.getSnapshot);
  const [state, setState] = useState<State>(empty);
  const scope = useRef<Scope | null>(null);
  const committed = useRef(onCommitted);
  committed.current = onCommitted;
  const current = (s: Scope) => s.active && scope.current === s && apiSession.getSnapshot().connected && apiSession.getSnapshot().generation === s.generation;
  const stop = (s: Scope) => {
    s.controller?.abort();
    s.controller = null;
    if (s.timer !== null) clearTimeout(s.timer);
    s.timer = null;
  };
  const readStatus = useCallback(async (s: Scope) => {
    if (!s.accountId || !current(s)) return;
    s.statusController?.abort();
    const controller = new AbortController();
    s.statusController = controller;
    try {
      const data = await api.getLibraryStatus(controller.signal);
      if (!current(s) || controller.signal.aborted) return;
      s.status = data.accounts.find(a => a.accountId.toLowerCase() === s.accountId!.toLowerCase()) ?? null;
      setState(old => ({ ...old, status: s.status }));
    } catch {
      if (current(s) && !controller.signal.aborted) setState(old => ({ ...old, error: 'Library status unavailable - showing cached library' }));
    }
  }, []);

  useEffect(() => {
    const s: Scope = { accountId, generation: session.generation, active: true, busy: false, controller: null, statusController: null, timer: null, status: null };
    scope.current = s;
    setState(empty);
    void readStatus(s);
    return () => { s.active = false; stop(s); s.statusController?.abort(); };
  }, [accountId, session.generation, readStatus]);

  const refreshStatus = useCallback(async () => {
    const s = scope.current;
    if (s) await readStatus(s);
  }, [readStatus]);

  const sync = useCallback(async () => {
    const s = scope.current;
    if (!s || !s.accountId || !current(s) || s.busy || !s.status?.canSync) return;
    s.busy = true;
    s.statusController?.abort();
    const controller = new AbortController();
    s.controller = controller;
    setState(old => ({ ...old, operation: null, busy: true, error: null }));
    const valid = () => current(s) && s.controller === controller && !controller.signal.aborted;
    const fail = () => {
      if (!valid()) return;
      s.busy = false;
      setState(old => ({ ...old, busy: false, error: refreshFailure }));
      void readStatus(s);
    };
    const accept = async (operation: LibraryOperation): Promise<void> => {
      if (!valid()) return;
      if (operation.accountId.toLowerCase() !== s.accountId!.toLowerCase()) { fail(); return; }
      setState(old => ({ ...old, operation }));
      if (operation.state === 'pending' || operation.state === 'running') {
        s.timer = setTimeout(async () => {
          s.timer = null;
          if (!valid()) return;
          try { await accept(await api.getLibraryOperation(operation.id, controller.signal)); }
          catch { fail(); }
        }, 1000);
        return;
      }
      if (operation.state !== 'succeeded') { fail(); return; }
      try {
        // Only a terminal success from this explicit operation refreshes games.
        await committed.current();
        if (!valid()) return;
        await readStatus(s);
        if (!valid()) return;
        s.busy = false;
        setState(old => ({ ...old, busy: false }));
      } catch { fail(); }
    };
    try { await accept(await api.syncLibrary(s.accountId, controller.signal)); }
    catch { fail(); }
  }, [readStatus]);

  const disconnect = useCallback(async () => {
    const s = scope.current;
    if (!s || !s.accountId || !current(s)) return;
    stop(s);
    s.statusController?.abort();
    const controller = new AbortController();
    s.controller = controller;
    s.busy = true;
    setState(old => ({ ...old, operation: null, busy: true, error: null }));
    const valid = () => current(s) && s.controller === controller && !controller.signal.aborted;
    try {
      await api.disconnectLibrary(s.accountId, controller.signal);
      if (!valid()) return;
      await committed.current();
      if (!valid()) return;
      await readStatus(s);
    } catch {
      if (valid()) setState(old => ({ ...old, error: 'Disconnect failed - showing cached library' }));
    } finally {
      if (valid()) { s.busy = false; setState(old => ({ ...old, busy: false })); }
    }
  }, [readStatus]);

  const visible = scope.current?.accountId === accountId && scope.current?.generation === session.generation && session.connected ? state : empty;
  return { ...visible, sync, disconnect, refreshStatus };
}
