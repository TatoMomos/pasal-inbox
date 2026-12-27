import { HttpClient, HttpResourceRef, httpResource } from '@angular/common/http';
import { DestroyRef, Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { Observable } from 'rxjs';
import { InboxLive } from './inbox-live';
import { Conversation, Message } from './models';

/** Inbox data for one open inbox page. Provided by the page, so it disconnects when the page closes. */
@Injectable()
export class InboxStore {
  private readonly http = inject(HttpClient);
  private readonly live = inject(InboxLive);

  readonly selectedId = signal<string | undefined>(undefined);
  readonly liveState = this.live.state;

  private readonly conversationsResource = httpResource<Conversation[]>(() => '/api/conversations');
  private readonly messagesResource = httpResource<Message[]>(() => {
    const id = this.selectedId();
    return id ? `/api/conversations/${id}/messages` : undefined;
  });

  readonly conversations = lastValue(this.conversationsResource);
  readonly messages = lastValue(this.messagesResource);
  readonly conversationsFailed = computed(() => !!this.conversationsResource.error());
  readonly messagesFailed = computed(() => !!this.messagesResource.error());
  readonly selected = computed(() => this.conversations()?.find((c) => c.id === this.selectedId()));

  private readonly refreshConversations = refresher(this.conversationsResource);
  private readonly refreshMessages = refresher(this.messagesResource);

  constructor() {
    const disconnect = this.live.connect({
      changed: (id) => {
        this.refreshConversations();
        if (id === this.selectedId()) this.refreshMessages();
      },
      connected: () => {
        this.refreshConversations();
        this.refreshMessages();
      },
    });
    inject(DestroyRef).onDestroy(disconnect);

    // Looking at a conversation marks it as read.
    effect(() => {
      const open = this.selected();
      if (open && open.unreadCount > 0) {
        untracked(() => this.http.post(`/api/conversations/${open.id}/read`, null).subscribe({ error: () => undefined }));
      }
    });
  }

  /** Reusing `messageId` when retrying makes sure the customer gets the reply once. */
  reply(conversationId: string, messageId: string, text: string): Observable<Message> {
    return this.http.post<Message>(`/api/conversations/${conversationId}/messages`, { id: messageId, text });
  }
}

function lastValue<T>(resource: HttpResourceRef<T | undefined>) {
  return computed(() => (resource.hasValue() ? resource.value() : undefined));
}

/** `reload()` does nothing while a request is running, so remember to reload once it finishes. */
function refresher(resource: HttpResourceRef<unknown>): () => void {
  const requested = signal(false);
  effect(() => {
    if (requested() && !resource.isLoading()) {
      untracked(() => {
        requested.set(false);
        resource.reload();
      });
    }
  });
  return () => requested.set(true);
}
