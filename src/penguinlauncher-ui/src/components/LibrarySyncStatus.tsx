import type { useLibrarySync } from '../hooks/useLibrarySync';
import type { LibrarySource } from '../types';
import { Button } from './ui/button';

const labels: Record<LibrarySource, string> = {
  local_only: 'Local only - ownership unverified', cached: 'Cached library', syncing: 'Syncing',
  refresh_failed: 'Refresh failed - showing cached library', disconnected: 'Disconnected - cached library',
  provider_unavailable: 'Online provider unavailable',
};

export function LibrarySyncStatus({ state }: { state: ReturnType<typeof useLibrarySync> }) {
  const { status, busy, error, sync, disconnect } = state;
  const canSync = status?.canSync === true && status.source !== 'disconnected' && status.source !== 'provider_unavailable' && status.source !== 'local_only';
  const lastSuccess = status?.lastSuccessAt ? new Date(status.lastSuccessAt) : null;
  return (
    <section aria-label="Account library status" className="mb-5 rounded-lg border border-border bg-card p-4 text-xs">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="min-w-0 space-y-1.5">
          <p role="status" className="font-medium">{busy ? 'Syncing' : status ? labels[status.source] : 'Select an account to view library status'}</p>
          {lastSuccess && !Number.isNaN(lastSuccess.getTime()) && <p className="text-muted-foreground">Last successful sync: <time dateTime={status!.lastSuccessAt!}>{lastSuccess.toLocaleString()}</time></p>}
          {status?.source === 'provider_unavailable' && <p className="text-muted-foreground">Online connectors are not available in this release. Cached titles remain available.</p>}
          {status?.source === 'local_only' && <p className="text-muted-foreground">Local discovery does not verify account ownership.</p>}
        </div>
        {status && <div className="flex flex-wrap gap-2">
          <Button size="sm" variant="outline" disabled={busy || !canSync} onClick={() => { void sync(); }}>{busy ? 'Syncing' : 'Sync library'}</Button>
          {(canSync || status.source === 'syncing') && <Button size="sm" variant="ghost" disabled={busy} onClick={() => { void disconnect(); }}>Disconnect library</Button>}
        </div>}
      </div>
      {error && <p role="alert" className="mt-3 text-destructive-foreground">{error}</p>}
    </section>
  );
}
