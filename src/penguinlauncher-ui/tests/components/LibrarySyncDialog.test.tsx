import React, { StrictMode, useState } from 'react';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { LibrarySyncDialog } from '../../src/components/LibrarySyncDialog';
import { AccountsManagerModal } from '../../src/components/AccountsManagerModal';
import { ApiSessionGate } from '../../src/components/ApiSessionGate';
import { api } from '../../src/api/client';
import { apiSession } from '../../src/api/session';
import type { Account } from '../../src/types';

const account: Account = { id: 'alice', displayName: 'Alice', platform: 'Steam', platformUserId: '123', isActive: true, sessionBackupPath: null, lastLogin: null };
const linked = { accountId: account.id, platform: account.platform, isLinked: true, lastSyncedAtUtc: '2026-10-01T12:00:00Z', gameCount: 7 };
const unlinked = { ...linked, isLinked: false, lastSyncedAtUtc: null, gameCount: 0 };
const info = { authorizationUrl: 'https://steamcommunity.com/dev/apikey', credentialLabel: 'API key', instructions: 'Copy your API key from your provider.' };
function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (reason: unknown) => void;
  const promise = new Promise<T>((done, fail) => { resolve = done; reject = fail; });
  return { promise, resolve, reject };
}
beforeEach(() => {
  apiSession.connect('AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA');
  vi.spyOn(api, 'getLibraryStatuses').mockResolvedValue([unlinked]);
  vi.spyOn(api, 'getLibraryLinkInfo').mockResolvedValue(info);
  vi.spyOn(api, 'linkLibrary').mockResolvedValue(undefined);
  vi.spyOn(api, 'syncLibrary').mockResolvedValue(undefined);
  vi.spyOn(api, 'unlinkLibrary').mockResolvedValue(undefined);
});
function show(overrides: Partial<React.ComponentProps<typeof LibrarySyncDialog>> = {}) {
  const props = { open: true, account, onOpenChange: vi.fn(), onRefresh: vi.fn(), ...overrides };
  const view = render(<StrictMode><LibrarySyncDialog {...props} /></StrictMode>);
  return { ...view, props };
}

describe('library dialog', () => {
  it.each([
    'http://steamcommunity.com/dev/apikey',
    'https://untrusted.example/authorize',
    'https://steamcommunity.com.untrusted.example/authorize',
    'https://steamcommunity.com:444/authorize',
    'https://user:secret@steamcommunity.com/authorize',
    'https://www.epicgames.com/id/login',
  ])('rejects an untrusted or wrong-platform authorization link: %s', async authorizationUrl => {
    vi.mocked(api.getLibraryLinkInfo).mockResolvedValue({ ...info, authorizationUrl });
    show();
    await screen.findByLabelText('API key');
    expect(screen.queryByRole('link')).not.toBeInTheDocument();
  });

  it('clears credentials when the same profile id changes its platform identity', async () => {
    const { rerender, props } = show();
    const input = await screen.findByLabelText('API key');
    fireEvent.change(input, { target: { value: 'synthetic-private' } });
    rerender(<StrictMode><LibrarySyncDialog {...props} account={{ ...account, platformUserId: 'different-user' }} /></StrictMode>);
    expect(await screen.findByLabelText('API key')).toHaveValue('');
    expect(api.linkLibrary).not.toHaveBeenCalled();
  });

  it.each(['Riot', 'LinuxNative'] as const)('does not offer controls or fetch for %s', platform => {
    show({ account: { ...account, platform } });
    expect(api.getLibraryStatuses).not.toHaveBeenCalled();
    expect(api.getLibraryLinkInfo).not.toHaveBeenCalled();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('announces load failure generically and allows retry', async () => {
    vi.mocked(api.getLibraryStatuses).mockRejectedValue(new Error('synthetic-secret'));
    show();
    expect(await screen.findByRole('alert')).toHaveTextContent('Unable to load library. Please try again.');
    expect(document.body).not.toHaveTextContent('synthetic-secret');
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([unlinked]);
    fireEvent.click(screen.getByRole('button', { name: 'Retry' }));
    expect(await screen.findByLabelText('API key')).toBeInTheDocument();
  });

  it('labels an uncontrolled password field and opens authorization safely', async () => {
    show();
    const input = await screen.findByLabelText('API key');
    expect(input).toHaveAttribute('type', 'password');
    expect(input).toHaveAttribute('autocomplete', 'off');
    expect(input).toHaveAccessibleDescription(info.instructions);
    const link = screen.getByRole('link', { name: /Authorize/ });
    expect(link).toHaveAttribute('href', info.authorizationUrl);
    expect(link).toHaveAttribute('target', '_blank');
    expect(link).toHaveAttribute('rel', 'noopener noreferrer');
    expect(screen.getByRole('dialog')).toHaveAccessibleName(/Alice/);
  });

  it('clears credentials before calling link, rejects duplicate submits and refreshes', async () => {
    const pending = deferred<void>();
    vi.mocked(api.linkLibrary).mockImplementation(() => {
      expect(screen.getByLabelText('API key')).toHaveValue('');
      return pending.promise;
    });
    const { props } = show();
    const input = await screen.findByLabelText('API key');
    fireEvent.change(input, { target: { value: 'synthetic-secret' } });
    const form = input.closest('form')!;
    fireEvent.submit(form);
    fireEvent.submit(form);
    expect(api.linkLibrary).toHaveBeenCalledExactlyOnceWith(account.id, 'synthetic-secret');
    expect(screen.getByRole('button', { name: 'Linking...' })).toBeDisabled();
    expect(document.body).not.toHaveTextContent('synthetic-secret');
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([linked]);
    await act(async () => pending.resolve());
    await waitFor(() => expect(props.onRefresh).toHaveBeenCalledOnce());
    expect(await screen.findByText('7 games')).toBeInTheDocument();
  });

  it('allows failed EA authorization replacement without unlinking the last successful library', async () => {
    const ea = { ...account, platform: 'EA' as const, platformUserId: '123456789' };
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([{ ...linked, platform: 'EA' }]);
    vi.mocked(api.getLibraryLinkInfo).mockResolvedValue({ ...info, authorizationUrl: 'https://www.ea.com/', credentialLabel: 'Website access token' });
    vi.mocked(api.syncLibrary).mockRejectedValue(new Error('expired-synthetic-token'));
    vi.mocked(api.linkLibrary).mockRejectedValue(new Error('invalid-synthetic-replacement'));
    const { props } = show({ account: ea });
    fireEvent.click(await screen.findByRole('button', { name: 'Sync library' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Unable to sync library. Please try again.');
    const input = await screen.findByLabelText('Website access token');
    fireEvent.change(input, { target: { value: 'synthetic-replacement' } });
    fireEvent.click(screen.getByRole('button', { name: 'Replace authorization' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Unable to link library. Please try again.');
    expect(api.linkLibrary).toHaveBeenCalledExactlyOnceWith(account.id, 'synthetic-replacement');
    expect(api.unlinkLibrary).not.toHaveBeenCalled();
    expect(screen.getByText('Library linked')).toBeInTheDocument();
    expect(screen.getByText('7 games')).toBeInTheDocument();
    expect(screen.getByText('2026-10-01T12:00:00Z')).toBeInTheDocument();
    expect(input).toHaveValue('');
    expect(props.onRefresh).not.toHaveBeenCalled();
    expect(document.body).not.toHaveTextContent('invalid-synthetic-replacement');
  });

  it.each(['Steam', 'Epic', 'EA'] as const)('publishes replacement authorization for a linked %s profile only after success', async platform => {
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([{ ...linked, platform }]);
    const pending = deferred<void>();
    vi.mocked(api.linkLibrary).mockReturnValue(pending.promise);
    const { props } = show({ account: { ...account, platform } });
    const input = await screen.findByLabelText('API key');
    fireEvent.change(input, { target: { value: 'synthetic-replacement' } });
    fireEvent.submit(input.closest('form')!);
    expect(input).toHaveValue('');
    expect(screen.getByRole('button', { name: 'Sync library' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Unlink library' })).toBeDisabled();
    expect(screen.getByText('7 games')).toBeInTheDocument();
    expect(props.onRefresh).not.toHaveBeenCalled();
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([{ ...linked, platform, gameCount: 9 }]);
    await act(async () => pending.resolve());
    expect(await screen.findByText('9 games')).toBeInTheDocument();
    expect(props.onRefresh).toHaveBeenCalledOnce();
    expect(api.linkLibrary).toHaveBeenCalledExactlyOnceWith(account.id, 'synthetic-replacement');
    expect(api.unlinkLibrary).not.toHaveBeenCalled();
  });

  it('clears replacement authorization when the bearer session changes', async () => {
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([linked]);
    show();
    fireEvent.change(await screen.findByLabelText('API key'), { target: { value: 'synthetic-replacement' } });
    await act(async () => { apiSession.connect('BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBA'); });
    expect(await screen.findByLabelText('API key')).toHaveValue('');
    expect(api.linkLibrary).not.toHaveBeenCalled();
  });

  it('keeps linked status and sync usable when replacement instructions fail to load', async () => {
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([linked]);
    vi.mocked(api.getLibraryLinkInfo).mockRejectedValue(new Error('synthetic-instructions-error'));
    show();
    expect(await screen.findByRole('alert')).toHaveTextContent('Unable to load library. Please try again.');
    expect(screen.getByText('7 games')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Sync library' })).toBeEnabled();
    expect(screen.queryByLabelText('API key')).not.toBeInTheDocument();
    vi.mocked(api.getLibraryLinkInfo).mockResolvedValue(info);
    fireEvent.click(screen.getByRole('button', { name: 'Retry' }));
    expect(await screen.findByLabelText('API key')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Replace authorization' })).toBeEnabled();
    expect(document.body).not.toHaveTextContent('synthetic-instructions-error');
  });

  it('blocks authorization replacement while unlink confirmation is open', async () => {
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([linked]);
    show();
    const input = await screen.findByLabelText('API key');
    fireEvent.change(input, { target: { value: 'synthetic-replacement' } });
    fireEvent.click(screen.getByRole('button', { name: 'Unlink library' }));
    expect(input).toBeDisabled();
    expect(input).toHaveValue('');
    expect(screen.getByRole('button', { name: 'Replace authorization' })).toBeDisabled();
    fireEvent.submit(input.closest('form')!);
    expect(api.linkLibrary).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(input).toBeEnabled();
  });

  it('keeps last successful sync data after failure and never echoes server errors', async () => {
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([linked]);
    const pending = deferred<void>();
    vi.mocked(api.syncLibrary).mockReturnValue(pending.promise);
    const { props } = show();
    const sync = await screen.findByRole('button', { name: 'Sync library' });
    const time = screen.getByText('2026-10-01T12:00:00Z');
    expect(time.tagName).toBe('TIME');
    fireEvent.click(sync);
    fireEvent.click(sync);
    expect(screen.getByRole('button', { name: 'Syncing...' })).toBeDisabled();
    expect(api.syncLibrary).toHaveBeenCalledOnce();
    await act(async () => pending.reject(new Error('synthetic-secret')));
    expect(await screen.findByRole('alert')).toHaveTextContent('Unable to sync library. Please try again.');
    expect(screen.getByText('7 games')).toBeInTheDocument();
    expect(time).toBeInTheDocument();
    expect(document.body).not.toHaveTextContent('synthetic-secret');
    expect(props.onRefresh).not.toHaveBeenCalled();
  });

  it('allows retrying a failed status refresh after a successful mutation', async () => {
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([linked]);
    const { props } = show();
    await screen.findByRole('button', { name: 'Sync library' });
    vi.mocked(api.getLibraryStatuses).mockRejectedValue(new Error('synthetic-secret'));
    fireEvent.click(screen.getByRole('button', { name: 'Sync library' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Unable to load library. Please try again.');
    expect(props.onRefresh).toHaveBeenCalledOnce();
    expect(screen.getByText('7 games')).toBeInTheDocument();
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([{ ...linked, gameCount: 9 }]);
    fireEvent.click(screen.getByRole('button', { name: 'Retry' }));
    expect(await screen.findByText('9 games')).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('a real library 401 returns to the secret-free disconnected gate', async () => {
    vi.mocked(api.linkLibrary).mockRestore();
    vi.mocked(fetch).mockResolvedValueOnce(new Response('{"error":"synthetic-secret"}', { status: 401 }));
    const onRefresh = vi.fn();
    render(<ApiSessionGate><LibrarySyncDialog open account={account} onOpenChange={vi.fn()} onRefresh={onRefresh} /></ApiSessionGate>);
    const input = await screen.findByLabelText('API key');
    fireEvent.change(input, { target: { value: 'synthetic-secret' } });
    fireEvent.submit(input.closest('form')!);
    expect(await screen.findByRole('heading', { name: 'Launcher disconnected' })).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(document.body).not.toHaveTextContent('synthetic-secret');
    expect(fetch).toHaveBeenCalledOnce();
    expect(onRefresh).not.toHaveBeenCalled();
  });

  it('refreshes after sync and requires explicit unlink confirmation with cancel', async () => {
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([linked]);
    const { props } = show();
    fireEvent.click(await screen.findByRole('button', { name: 'Sync library' }));
    await waitFor(() => expect(props.onRefresh).toHaveBeenCalledOnce());
    fireEvent.click(screen.getByRole('button', { name: 'Unlink library' }));
    expect(api.unlinkLibrary).not.toHaveBeenCalled();
    expect(screen.getByRole('button', { name: 'Cancel' })).toHaveFocus();
    fireEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(api.unlinkLibrary).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Unlink library' }));
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([unlinked]);
    fireEvent.click(screen.getByRole('button', { name: 'Confirm unlink' }));
    await waitFor(() => expect(api.unlinkLibrary).toHaveBeenCalledExactlyOnceWith(account.id));
    await waitFor(() => expect(props.onRefresh).toHaveBeenCalledTimes(2));
    expect(await screen.findByLabelText('API key')).toHaveValue('');
  });

  it('protects pending unlink and preserves data on failure', async () => {
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([linked]);
    const pending = deferred<void>();
    vi.mocked(api.unlinkLibrary).mockReturnValue(pending.promise);
    const { props } = show();
    fireEvent.click(await screen.findByRole('button', { name: 'Unlink library' }));
    const confirm = screen.getByRole('button', { name: 'Confirm unlink' });
    fireEvent.click(confirm);
    fireEvent.click(confirm);
    expect(screen.getByRole('button', { name: 'Unlinking...' })).toBeDisabled();
    expect(api.unlinkLibrary).toHaveBeenCalledOnce();
    await act(async () => pending.reject(new Error('synthetic-secret')));
    expect(await screen.findByRole('alert')).toHaveTextContent('Unable to unlink library. Please try again.');
    expect(screen.getByText('7 games')).toBeInTheDocument();
    expect(props.onRefresh).not.toHaveBeenCalled();
    expect(document.body).not.toHaveTextContent('synthetic-secret');
  });

  it.each(['link', 'unlink'] as const)('reloads the reopened dialog after a detached %s completes', async action => {
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([action === 'link' ? unlinked : linked]);
    const pending = deferred<void>();
    vi.mocked(action === 'link' ? api.linkLibrary : api.unlinkLibrary).mockReturnValue(pending.promise);
    const { rerender, props } = show();
    const input = await screen.findByLabelText('API key');
    if (action === 'link') {
      fireEvent.change(input, { target: { value: 'synthetic-secret' } });
      fireEvent.submit(input.closest('form')!);
    } else {
      fireEvent.click(screen.getByRole('button', { name: 'Unlink library' }));
      fireEvent.click(screen.getByRole('button', { name: 'Confirm unlink' }));
    }
    rerender(<StrictMode><LibrarySyncDialog {...props} open={false} /></StrictMode>);
    rerender(<StrictMode><LibrarySyncDialog {...props} /></StrictMode>);
    await screen.findByLabelText('API key');
    expect(screen.getByText(action === 'link' ? 'Library not linked' : 'Library linked')).toBeInTheDocument();
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([action === 'link' ? linked : unlinked]);
    await act(async () => pending.resolve());
    expect(await screen.findByText(action === 'link' ? 'Library linked' : 'Library not linked')).toBeInTheDocument();
    expect(await screen.findByRole('button', { name: action === 'link' ? 'Sync library' : 'Link library' })).toBeEnabled();
    expect(props.onRefresh).not.toHaveBeenCalled();
    expect(screen.getByLabelText('API key')).toHaveValue('');
  });

  it('ignores completion after close and reopen while retaining mutation busy protection', async () => {
    const pending = deferred<void>();
    vi.mocked(api.linkLibrary).mockReturnValue(pending.promise);
    const { rerender, props } = show();
    fireEvent.change(await screen.findByLabelText('API key'), { target: { value: 'synthetic-secret' } });
    fireEvent.submit(screen.getByLabelText('API key').closest('form')!);
    rerender(<StrictMode><LibrarySyncDialog {...props} open={false} /></StrictMode>);
    rerender(<StrictMode><LibrarySyncDialog {...props} /></StrictMode>);
    await screen.findByLabelText('API key');
    expect(screen.getByRole('button', { name: 'Linking...' })).toBeDisabled();
    await act(async () => pending.resolve());
    expect(props.onRefresh).not.toHaveBeenCalled();
    await waitFor(() => expect(screen.getByRole('button', { name: 'Link library' })).toBeEnabled());
  });

  it('ignores old account loads and unmounted mutation completion', async () => {
    const pendingInfo = deferred<typeof info>();
    vi.mocked(api.getLibraryLinkInfo).mockImplementation(id => id === 'alice' ? pendingInfo.promise : Promise.resolve({ ...info, credentialLabel: 'Authorization code' }));
    const { rerender, props, unmount } = show();
    rerender(<StrictMode><LibrarySyncDialog {...props} account={{ ...account, id: 'bob', displayName: 'Bob' }} /></StrictMode>);
    await screen.findByLabelText('Authorization code');
    await act(async () => pendingInfo.resolve(info));
    expect(screen.queryByLabelText('API key')).not.toBeInTheDocument();
    const pendingLink = deferred<void>();
    vi.mocked(api.linkLibrary).mockReturnValue(pendingLink.promise);
    fireEvent.change(screen.getByLabelText('Authorization code'), { target: { value: 'synthetic-secret' } });
    fireEvent.submit(screen.getByLabelText('Authorization code').closest('form')!);
    unmount();
    await act(async () => pendingLink.resolve());
    expect(props.onRefresh).not.toHaveBeenCalled();
  });

  it('does not render unsafe authorization URLs or leak failed link/load errors', async () => {
    vi.mocked(api.getLibraryLinkInfo).mockResolvedValue({ ...info, authorizationUrl: 'javascript:alert(1)' });
    vi.mocked(api.linkLibrary).mockRejectedValue(new Error('synthetic-secret'));
    show();
    const input = await screen.findByLabelText('API key');
    expect(screen.queryByRole('link')).not.toBeInTheDocument();
    fireEvent.change(input, { target: { value: 'synthetic-secret' } });
    fireEvent.submit(input.closest('form')!);
    expect(await screen.findByRole('alert')).toHaveTextContent('Unable to link library. Please try again.');
    expect(input).toHaveValue('');
    expect(document.body).not.toHaveTextContent('synthetic-secret');
  });

  it('ignores completion after the bearer session changes', async () => {
    const pending = deferred<void>();
    vi.mocked(api.syncLibrary).mockReturnValue(pending.promise);
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([linked]);
    const { props } = show();
    fireEvent.click(await screen.findByRole('button', { name: 'Sync library' }));
    apiSession.connect('BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBA');
    await act(async () => pending.resolve());
    expect(props.onRefresh).not.toHaveBeenCalled();
  });
});

describe('account manager library integration', () => {
  it('refreshes row labels after linking and keeps keyboard focus trapped in the library dialog', async () => {
    const onRefresh = vi.fn();
    render(<AccountsManagerModal open onOpenChange={vi.fn()} accounts={[account]} onSwapAccount={vi.fn()} onRefresh={onRefresh} swappingAccountId={null} />);
    const origin = await screen.findByRole('button', { name: 'Link library for Alice' });
    await waitFor(() => expect(origin).toBeEnabled());
    origin.focus();
    fireEvent.click(origin);
    const input = await screen.findByLabelText('API key');
    const authorization = screen.getByRole('link', { name: /Authorize/ });
    const close = screen.getByRole('button', { name: 'Close' });
    close.focus();
    fireEvent.keyDown(close, { key: 'Tab' });
    expect(authorization).toHaveFocus();
    fireEvent.keyDown(authorization, { key: 'Tab', shiftKey: true });
    expect(close).toHaveFocus();
    fireEvent.change(input, { target: { value: 'synthetic-secret' } });
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([linked]);
    fireEvent.submit(input.closest('form')!);
    await waitFor(() => expect(onRefresh).toHaveBeenCalledOnce());
    await screen.findByRole('button', { name: 'Sync library' });
    fireEvent.keyDown(document.activeElement!, { key: 'Escape' });
    await waitFor(() => expect(screen.getByRole('button', { name: 'Sync library for Alice' })).toHaveFocus());
  });

  it('offers link/sync only for supported accounts and restores focus on Escape', async () => {
    vi.mocked(api.getLibraryStatuses).mockResolvedValue([linked]);
    const onRefresh = vi.fn();
    function Manager() {
      const [open, setOpen] = useState(true);
      return <AccountsManagerModal open={open} onOpenChange={setOpen} accounts={[account,
        { ...account, id: 'epic', displayName: 'Epic user', platform: 'Epic' },
        { ...account, id: 'ea', displayName: 'EA user', platform: 'EA' },
        { ...account, id: 'riot', displayName: 'Riot user', platform: 'Riot' },
        { ...account, id: 'linux', displayName: 'Linux user', platform: 'LinuxNative' },
      ]} onSwapAccount={vi.fn()} onRefresh={onRefresh} swappingAccountId={null} />;
    }
    render(<Manager />);
    const origin = await screen.findByRole('button', { name: 'Sync library for Alice' });
    expect(screen.getByRole('button', { name: 'Link library for Epic user' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Link library for EA user' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /library for (Riot|Linux)/ })).not.toBeInTheDocument();
    origin.focus();
    fireEvent.click(origin);
    const dialog = await screen.findByRole('dialog', { name: 'Library for Alice' });
    fireEvent.click(await within(dialog).findByRole('button', { name: 'Sync library' }));
    await waitFor(() => expect(onRefresh).toHaveBeenCalledOnce());
    fireEvent.keyDown(document.activeElement!, { key: 'Escape' });
    await waitFor(() => expect(origin).toHaveFocus());
    expect(screen.getByRole('dialog', { name: 'Account Hot-Switcher & Manager' })).toBeInTheDocument();
  });
});
