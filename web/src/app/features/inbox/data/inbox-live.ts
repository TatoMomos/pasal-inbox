import { DOCUMENT, Service, inject, signal } from '@angular/core';
import { HubConnection, HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import { Session } from '../../../core/session';

const RETRY_MS = 5000;
/** A forgotten background tab would otherwise keep a server awake that sleeps when unused. */
const HIDDEN_MS = 5 * 60_000;

export type LiveState = 'connecting' | 'live' | 'offline';

export interface LiveHandlers {
  changed: (conversationId: string) => void;
  /** Called on every (re)connection, because changes may have been missed before it. */
  connected: () => void;
}

/** The SignalR connection that says which conversations changed. */
@Service()
export class InboxLive {
  private readonly session = inject(Session);
  private readonly document = inject(DOCUMENT);
  private readonly current = signal<LiveState>('connecting');
  readonly state = this.current.asReadonly();

  /**
   * Connects, and keeps retrying while the page is in view. A page that stays hidden disconnects, and catches up
   * once it is looked at again. Returns a function that disconnects for good.
   */
  connect(handlers: LiveHandlers): () => void {
    let disconnect: (() => void) | undefined = this.open(handlers);
    let timer: ReturnType<typeof setTimeout> | undefined;
    const onVisibility = () => {
      clearTimeout(timer);
      if (this.document.visibilityState === 'hidden') {
        timer = setTimeout(() => {
          disconnect?.();
          disconnect = undefined;
        }, HIDDEN_MS);
      } else {
        disconnect ??= this.open(handlers);
      }
    };
    this.document.addEventListener('visibilitychange', onVisibility);
    return () => {
      this.document.removeEventListener('visibilitychange', onVisibility);
      clearTimeout(timer);
      disconnect?.();
    };
  }

  private open(handlers: LiveHandlers): () => void {
    const hub = new HubConnectionBuilder()
      .withUrl('/hubs/inbox')
      .withAutomaticReconnect({
        nextRetryDelayInMilliseconds: () => {
          // Reconnecting can't work once the session is over, and this is the only request an idle page makes.
          void this.session.check();
          return RETRY_MS;
        },
      })
      .configureLogging(LogLevel.None)
      .build();
    let stopped = false;
    let timer: ReturnType<typeof setTimeout> | undefined;

    const up = () => {
      this.current.set('live');
      handlers.connected();
    };
    hub.on('conversationChanged', handlers.changed);
    hub.onreconnecting(() => this.current.set('offline'));
    hub.onreconnected(up);

    // Automatic reconnect doesn't cover the first connection.
    const start = async (connection: HubConnection) => {
      try {
        await connection.start();
        if (!stopped) up();
      } catch {
        if (stopped) return;
        this.current.set('offline');
        void this.session.check();
        timer = setTimeout(() => void start(connection), RETRY_MS);
      }
    };
    void start(hub);

    return () => {
      stopped = true;
      clearTimeout(timer);
      void hub.stop();
    };
  }
}
