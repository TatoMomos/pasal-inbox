import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, ElementRef, afterRenderEffect, computed, inject, input, linkedSignal, signal, viewChild } from '@angular/core';
import { FormField, form, readonly } from '@angular/forms/signals';
import { isReplyWindowOver, percentTooLong } from '../data/channel-rules';
import { InboxStore } from '../data/inbox-store';
import { ChannelKind, Message, Suggestion } from '../data/models';
import { SuggestionPanel } from '../suggestion-panel/suggestion-panel';

interface SendState {
  sending: boolean;
  failed: boolean;
  /** Another agent sent the same suggestion first. */
  alreadySent?: boolean;
  /** Kept after a failure so that retrying the same text can't send it twice. */
  attempt?: { id: string; text: string; suggestionId?: string };
}

@Component({
  selector: 'pasal-conversation-thread',
  imports: [DatePipe, FormField, SuggestionPanel],
  templateUrl: './conversation-thread.html',
  styleUrl: './conversation-thread.scss',
})
export class ConversationThread {
  protected readonly store = inject(InboxStore);
  private readonly log = viewChild<ElementRef<HTMLElement>>('log');
  private readonly replyBox = viewChild<ElementRef<HTMLTextAreaElement>>('replyBox');

  readonly conversationId = input.required<string>();
  readonly customerName = input.required<string>();
  readonly channel = input.required<ChannelKind>();
  readonly messages = input.required<Message[]>();

  // The draft and its send state belong to one conversation.
  private readonly draft = linkedSignal({ source: this.conversationId, computation: () => ({ text: '' }) });
  /** The suggestion the draft started from, so the server knows it was approved. */
  private readonly usedSuggestion = linkedSignal<string, string | undefined>({
    source: this.conversationId,
    computation: () => undefined,
  });
  protected readonly hasDraft = computed(() => this.draft().text.trim().length > 0);
  protected readonly send = linkedSignal<string, SendState>({
    source: this.conversationId,
    computation: () => ({ sending: false, failed: false }),
  });
  protected readonly replyForm = form(this.draft, (path) => {
    readonly(path.text, () => this.send().sending);
  });
  protected readonly tooLong = computed(() => percentTooLong(this.channel(), this.draft().text.trim()));
  protected readonly canSend = computed(
    () => !this.send().sending && this.hasDraft() && this.tooLong() === 0,
  );

  private readonly now = signal(Date.now());
  protected readonly windowOver = computed(() => isReplyWindowOver(this.channel(), this.messages(), this.now()));

  constructor() {
    const clock = setInterval(() => this.now.set(Date.now()), 60_000);
    inject(DestroyRef).onDestroy(() => clearInterval(clock));
    afterRenderEffect(() => {
      this.messages();
      this.scrollToEnd();
    });
  }

  protected scrollToEnd(): void {
    const el = this.log()?.nativeElement;
    if (el) el.scrollTop = el.scrollHeight;
  }

  protected use(suggestion: Suggestion): void {
    this.draft.set({ text: suggestion.text });
    this.usedSuggestion.set(suggestion.id);
    this.replyBox()?.nativeElement.focus();
  }

  protected submit(event: Event): void {
    event.preventDefault();
    if (!this.canSend()) return;

    const conversationId = this.conversationId();
    const text = this.draft().text.trim();
    const previous = this.send().attempt;
    const suggestionId = this.usedSuggestion();
    const attempt =
      previous?.text === text && previous.suggestionId === suggestionId
        ? previous
        : { id: crypto.randomUUID(), text, suggestionId };
    this.send.set({ sending: true, failed: false, attempt });

    const stillOpen = () => this.conversationId() === conversationId;
    this.store.reply(conversationId, attempt.id, text, suggestionId).subscribe({
      next: () => {
        if (!stillOpen()) return;
        this.send.set({ sending: false, failed: false });
        this.draft.set({ text: '' });
        this.usedSuggestion.set(undefined);
      },
      error: (error: HttpErrorResponse) => {
        if (!stillOpen()) return;
        const alreadySent = error.status === 409;
        // Sending again after this is a deliberate new reply, not the same suggestion.
        if (alreadySent) this.usedSuggestion.set(undefined);
        this.send.set({ sending: false, failed: true, alreadySent, attempt });
      },
    });
  }

  protected submitOnEnter(event: Event): void {
    const key = event as KeyboardEvent;
    // Enter also confirms a word in Nepali and other input methods, so leave that alone.
    if (!key.shiftKey && !key.isComposing) this.submit(event);
  }
}
