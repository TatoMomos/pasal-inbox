import { DatePipe } from '@angular/common';
import { Component, ElementRef, afterRenderEffect, computed, inject, input, linkedSignal, viewChild } from '@angular/core';
import { FormField, form, maxLength, readonly } from '@angular/forms/signals';
import { InboxStore } from '../data/inbox-store';
import { Message } from '../data/models';

const MAX_LENGTH = 4096;

interface SendState {
  sending: boolean;
  failed: boolean;
  /** Kept after a failure so that retrying the same text can't send it twice. */
  attempt?: { id: string; text: string };
}

@Component({
  selector: 'pasal-conversation-thread',
  imports: [DatePipe, FormField],
  templateUrl: './conversation-thread.html',
  styleUrl: './conversation-thread.scss',
})
export class ConversationThread {
  private readonly store = inject(InboxStore);
  private readonly log = viewChild<ElementRef<HTMLElement>>('log');

  readonly conversationId = input.required<string>();
  readonly customerName = input.required<string>();
  readonly messages = input.required<Message[]>();

  // The draft and its send state belong to one conversation.
  private readonly draft = linkedSignal({ source: this.conversationId, computation: () => ({ text: '' }) });
  protected readonly send = linkedSignal<string, SendState>({
    source: this.conversationId,
    computation: () => ({ sending: false, failed: false }),
  });
  protected readonly replyForm = form(this.draft, (path) => {
    maxLength(path.text, MAX_LENGTH);
    readonly(path.text, () => this.send().sending);
  });
  protected readonly canSend = computed(
    () => !this.send().sending && this.replyForm().valid() && this.draft().text.trim().length > 0,
  );

  constructor() {
    afterRenderEffect(() => {
      this.messages();
      const el = this.log()?.nativeElement;
      if (el) el.scrollTop = el.scrollHeight;
    });
  }

  protected submit(event: Event): void {
    event.preventDefault();
    if (!this.canSend()) return;

    const conversationId = this.conversationId();
    const text = this.draft().text.trim();
    const previous = this.send().attempt;
    const attempt = previous?.text === text ? previous : { id: crypto.randomUUID(), text };
    this.send.set({ sending: true, failed: false, attempt });

    const stillOpen = () => this.conversationId() === conversationId;
    this.store.reply(conversationId, attempt.id, text).subscribe({
      next: () => {
        if (!stillOpen()) return;
        this.send.set({ sending: false, failed: false });
        this.draft.set({ text: '' });
      },
      error: () => {
        if (stillOpen()) this.send.set({ sending: false, failed: true, attempt });
      },
    });
  }

  protected submitOnEnter(event: Event): void {
    const key = event as KeyboardEvent;
    // Enter also confirms a word in Nepali and other input methods, so leave that alone.
    if (!key.shiftKey && !key.isComposing) this.submit(event);
  }
}
