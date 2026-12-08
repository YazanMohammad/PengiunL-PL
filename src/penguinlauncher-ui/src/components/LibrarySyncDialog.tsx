import React, { useEffect, useId, useLayoutEffect, useRef, useState, useSyncExternalStore } from 'react';
import { Dialog, DialogContent, DialogHeader, DialogTitle, DialogDescription } from './ui/dialog';
import { Button } from './ui/button';
import { Input } from './ui/input';
import { api, type LibraryLinkInfo, type LibraryStatus } from '../api/client';
import { apiSession } from '../api/session';
import { invalidateDetachedLibraryMutation, libraryChanges } from '../api/libraryChanges';
import type { Account } from '../types';

interface LibrarySyncDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  account: Account;
  onRefresh: () => void;
}

type Mutation = 'link' | 'sync' | 'unlink';

const authorizationHosts: Partial<Record<Account['platform'], readonly string[]>> = {
  Steam: ['steamcommunity.com'],
  Epic: ['www.epicgames.com', 'epicgames.com'],
  EA: ['www.ea.com', 'accounts.ea.com'],
};

function authorizationHref(value: string | null, platform: Account['platform']) {
  if (!value) return undefined;
  try {
    const url = new URL(value);
    return url.protocol === 'https:' && !url.username && !url.password && !url.port &&
      authorizationHosts[platform]?.includes(url.hostname) ? url.href : undefined;
  } catch { return undefined; }
}

export const LibrarySyncDialog: React.FC<LibrarySyncDialogProps> = ({ open, onOpenChange, account, onRefresh }) => {
  const id = useId();
  const credentialRef = useRef<HTMLInputElement>(null);
  const session = useSyncExternalStore(apiSession.subscribe, apiSession.getSnapshot);
  const libraryRevision = useSyncExternalStore(libraryChanges.subscribe, libraryChanges.getSnapshot);
  const supported = ['Steam', 'Epic', 'EA'].includes(account.platform);
  const [status, setStatus] = useState<LibraryStatus | null>(null);
  const [info, setInfo] = useState<LibraryLinkInfo | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<Mutation | null>(null);
  const [confirmUnlink, setConfirmUnlink] = useState(false);
  const [reload, setReload] = useState(0);
  const mutationLock = useRef(false);
  const mounted = useRef(false);
  const context = useRef<object | null>(null);

  useLayoutEffect(() => {
    mounted.current = true;
    return () => { mounted.current = false; };
  }, []);

  // Commit-time identities avoid render-time ref writes and survive React 18
  // effect replay. Closing/reopening or switching accounts invalidates old work.
  useLayoutEffect(() => {
    context.current = {};
    setStatus(null);
    setInfo(null);
    setError(null);
    setConfirmUnlink(false);
    setLoading(true);
    if (credentialRef.current) credentialRef.current.value = '';
    return () => {
      context.current = null;
      if (credentialRef.current) credentialRef.current.value = '';
    };
  }, [open, account.id, account.platform, account.platformUserId, session.generation]);

  useEffect(() => {
    if (!open || !supported || !session.connected) return;
    let active = true;
    const identity = context.current;
    const current = () => active && context.current === identity &&
      apiSession.getSnapshot().generation === session.generation;
    setLoading(true);
    setError(null);
    async function load() {
      try {
        const statuses = await api.getLibraryStatuses();
        if (!current()) return;
        const next = statuses.find(item => item.accountId === account.id) ?? {
          accountId: account.id, platform: account.platform, isLinked: false, lastSyncedAtUtc: null, gameCount: 0,
        };
        setStatus(next);
        const linkInfo = await api.getLibraryLinkInfo(account.id);
        if (!current()) return;
        setInfo(linkInfo);
      } catch {
        if (current()) setError('Unable to load library. Please try again.');
      } finally {
        if (current()) setLoading(false);
      }
    }
    void load();
    return () => { active = false; };
  }, [open, supported, account.id, account.platform, account.platformUserId, session, reload, libraryRevision]);

  async function mutate(action: Mutation, operation: () => Promise<void>) {
    if (mutationLock.current || loading || !open || !supported || !session.connected) return;
    mutationLock.current = true;
    const identity = context.current;
    const generation = session.generation;
    const current = () => mounted.current && context.current === identity &&
      apiSession.getSnapshot().generation === generation;
    setBusy(action);
    setError(null);
    try {
      await operation();
      if (!current()) {
        invalidateDetachedLibraryMutation(generation);
        return;
      }
      setConfirmUnlink(false);
      onRefresh();
      setReload(value => value + 1);
    } catch {
      if (current()) setError(`Unable to ${action} library. Please try again.`);
    } finally {
      mutationLock.current = false;
      if (mounted.current) setBusy(null);
    }
  }

  const submit = (event: React.FormEvent) => {
    event.preventDefault();
    const input = credentialRef.current;
    const credential = input?.value ?? '';
    if (input) input.value = '';
    if (!credential.trim() || confirmUnlink) return;
    void mutate('link', () => api.linkLibrary(account.id, credential));
  };

  if (!supported) return null;
  const disabled = loading || busy !== null || !session.connected;
  const href = authorizationHref(info?.authorizationUrl ?? null, account.platform);
  return <Dialog open={open} onOpenChange={onOpenChange}>
    <DialogContent className="border-border bg-card">
      <DialogHeader>
        <DialogTitle>Library for {account.displayName}</DialogTitle>
        <DialogDescription>Link your {account.platform} library to discover and sync your games.</DialogDescription>
      </DialogHeader>
      {error && <p id={`${id}-error`} role="alert" className="rounded-md border border-destructive bg-background p-3 text-sm text-red-300">{error}</p>}
      {loading && <p role="status">Loading library...</p>}
      {!loading && error === 'Unable to load library. Please try again.' && <Button onClick={() => setReload(value => value + 1)} disabled={disabled}>Retry</Button>}
      {status && <div className="space-y-2 text-sm">
        <p>{status.isLinked ? 'Library linked' : 'Library not linked'}</p>
        <p>{status.gameCount} {status.gameCount === 1 ? 'game' : 'games'}</p>
        <p>Last successful sync: {status.lastSyncedAtUtc
          ? <time dateTime={status.lastSyncedAtUtc}>{status.lastSyncedAtUtc}</time> : 'Never'}</p>
      </div>}
      {status && info && <form onSubmit={submit} className="space-y-3" aria-busy={busy === 'link'}>
        {status.isLinked && <p className="text-sm text-muted-foreground">Replace expired authorization here. Your last successful library stays available if replacement fails.</p>}
        <p id={`${id}-instructions`} className="text-sm text-muted-foreground">{info.instructions}</p>
        {href && <a href={href} target="_blank" rel="noopener noreferrer" className="text-primary underline">Authorize with {account.platform} (opens in a new tab)</a>}
        <label htmlFor={`${id}-credential`} className="block text-sm">{info.credentialLabel}</label>
        <Input id={`${id}-credential`} ref={credentialRef} type="password" name="platformAuthorization" autoComplete="off" spellCheck={false} maxLength={16384} required
          aria-describedby={`${id}-instructions${error ? ` ${id}-error` : ''}`} disabled={disabled || confirmUnlink} />
        <Button type="submit" disabled={disabled || confirmUnlink}>{busy === 'link' ? <span role="status">Linking...</span> : status.isLinked ? 'Replace authorization' : 'Link library'}</Button>
      </form>}
      {status?.isLinked && <div className="flex flex-wrap gap-2">
        <Button disabled={disabled || confirmUnlink} onClick={() => void mutate('sync', () => api.syncLibrary(account.id))}>
          {busy === 'sync' ? <span role="status">Syncing...</span> : 'Sync library'}
        </Button>
        <Button variant="outline" disabled={disabled || confirmUnlink} onClick={() => {
          if (credentialRef.current) credentialRef.current.value = '';
          setConfirmUnlink(true);
        }}>Unlink library</Button>
      </div>}
      {status?.isLinked && confirmUnlink && <div role="group" aria-labelledby={`${id}-confirm`} className="space-y-3 rounded-md border border-border p-3">
        <p id={`${id}-confirm`}>Unlink this library? Its synced games and saved authorization will be removed from this profile. This does not log out the platform launcher. You will need to authorize again to sync.</p>
        <div className="flex flex-wrap gap-2">
          <Button variant="outline" autoFocus disabled={disabled} onClick={() => setConfirmUnlink(false)}>Cancel</Button>
          <Button variant="destructive" disabled={disabled} onClick={() => void mutate('unlink', () => api.unlinkLibrary(account.id))}>
            {busy === 'unlink' ? <span role="status">Unlinking...</span> : 'Confirm unlink'}
          </Button>
        </div>
      </div>}
    </DialogContent>
  </Dialog>;
};
