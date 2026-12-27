import { DOCUMENT } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Session } from '../../../core/session';
import { InboxLive, LiveHandlers } from './inbox-live';

describe('InboxLive', () => {
  it('disconnects a page that stays hidden and reconnects when it is looked at', () => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({ providers: [{ provide: Session, useValue: {} }] });
    const live = TestBed.inject(InboxLive);
    const document = TestBed.inject(DOCUMENT);
    let open = 0;
    const connections = vi.spyOn(live as unknown as { open: (h: LiveHandlers) => () => void }, 'open').mockImplementation(() => {
      open++;
      return () => open--;
    });
    const visibility = vi.spyOn(document, 'visibilityState', 'get');
    const show = (state: DocumentVisibilityState) => {
      visibility.mockReturnValue(state);
      document.dispatchEvent(new Event('visibilitychange'));
    };

    const disconnect = live.connect({ changed: () => undefined, connected: () => undefined });
    show('hidden');
    vi.advanceTimersByTime(60_000);
    show('visible');
    vi.advanceTimersByTime(600_000);
    expect([open, connections.mock.calls.length]).toEqual([1, 1]);

    show('hidden');
    vi.advanceTimersByTime(600_000);
    expect(open).toBe(0);
    show('visible');
    expect(open).toBe(1);

    disconnect();
    show('visible');
    expect(open).toBe(0);
    vi.useRealTimers();
    vi.restoreAllMocks();
  });
});
