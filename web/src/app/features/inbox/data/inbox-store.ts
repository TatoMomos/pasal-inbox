import { HttpClient, HttpResourceRef, httpResource } from '@angular/common/http';
import { DestroyRef, Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { Observable, Subscription } from 'rxjs';
import { InboxLive } from './inbox-live';
import { Conversation, Message, Suggestion, SuggestionState } from './models';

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

  private readonly info = httpResource<{ aiEnabled: boolean }>(() => '/api/info');
  readonly aiEnabled = computed(() => this.info.hasValue() && this.info.value().aiEnabled);

  readonly conversations = lastValue(this.conversationsResource);
  readonly messages = lastValue(this.messagesResource);
  readonly conversationsFailed = computed(() => !!this.conversationsResource.error());
  readonly messagesFailed = computed(() => !!this.messagesResource.error());
  readonly selected = computed(() => this.conversations()?.find((c) => c.id === this.selectedId()));

  /** The customer message waiting for an answer, if the last word is theirs. */
  private readonly unanswered = computed(() => {
    const last = this.messages()?.at(-1);
    return last?.direction === 'Inbound' ? last.id : undefined;
  });
  private readonly suggestionResult = signal<{ messageId: string; state: SuggestionState } | undefined>(undefined);
  private suggestionRequest?: Subscription;

  /** Undefined when AI is off or there is nothing to answer. */
  readonly suggestion = computed<SuggestionState | undefined>(() => {
    const messageId = this.unanswered();
    if (!messageId || !this.aiEnabled()) return undefined;
    const result = this.suggestionResult();
    return result?.messageId === messageId ? result.state : { kind: 'loading' };
  });

  private readonly refreshConversations = refresher(this.conversationsResource);
  private readonly refreshMessages = refresher(this.messagesResource);

  private conversationChanged?: () => void;

  constructor() {
    const disconnect = this.live.connect({
      changed: (id) => {
        this.refreshConversations();
        if (id !== this.selectedId()) return;
        this.refreshMessages();
        this.conversationChanged?.();
      },
      connected: () => {
        this.refreshConversations();
        this.refreshMessages();
        this.conversationChanged?.();
      },
    });
    inject(DestroyRef).onDestroy(() => {
      disconnect();
      this.suggestionRequest?.unsubscribe();
    });

    // Draft a reply for the open conversation. The server returns the same draft if there already is one.
    effect(() => {
      if (this.aiEnabled() && this.unanswered()) untracked(() => this.suggest(false));
    });

    // Looking at a conversation marks it as read.
    effect(() => {
      const open = this.selected();
      if (open && open.unreadCount > 0) {
        untracked(() => this.http.post(`/api/conversations/${open.id}/read`, null).subscribe({ error: () => undefined }));
      }
    });
  }

  /** Called when the open conversation may have changed on the server. */
  onConversationChanged(callback: () => void): void {
    this.conversationChanged = callback;
  }

  /** Reusing `messageId` when retrying makes sure the customer gets the reply once. */
  reply(conversationId: string, messageId: string, text: string, suggestionId?: string): Observable<Message> {
    return this.http.post<Message>(`/api/conversations/${conversationId}/messages`, { id: messageId, text, suggestionId });
  }

  suggest(again: boolean): void {
    const messageId = this.unanswered();
    if (!messageId) return;
    const set = (state: SuggestionState) => this.suggestionResult.set({ messageId, state });

    this.suggestionRequest?.unsubscribe();
    set({ kind: 'loading' });
    this.suggestionRequest = this.http
      .post<Suggestion | null>(`/api/conversations/${this.selectedId()}/suggestion`, { again })
      .subscribe({
        next: (s) => {
          // A newer message can arrive while the AI is working; its own request follows.
          if (s && s.answersMessageId !== messageId) return;
          set(s?.status === 'Proposed' ? { kind: 'ready', suggestion: s } : { kind: 'none' });
        },
        error: () => set({ kind: 'failed' }),
      });
  }

  discard(suggestion: Suggestion): void {
    this.suggestionResult.set({ messageId: suggestion.answersMessageId, state: { kind: 'none' } });
    this.http
      .post(`/api/conversations/${this.selectedId()}/suggestion/${suggestion.id}/discard`, null)
      .subscribe({ error: () => undefined });
  }
}

export function lastValue<T>(resource: HttpResourceRef<T | undefined>) {
  return computed(() => (resource.hasValue() ? resource.value() : undefined));
}

/** `reload()` does nothing while a request is running, so remember to reload once it finishes. */
export function refresher(resource: HttpResourceRef<unknown>): () => void {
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
