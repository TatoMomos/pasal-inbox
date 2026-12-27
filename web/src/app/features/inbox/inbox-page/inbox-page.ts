import { Component, effect, inject, input } from '@angular/core';
import { ApiStatus } from '../../../core/api-status';
import { ConversationList } from '../conversation-list/conversation-list';
import { ConversationThread } from '../conversation-thread/conversation-thread';
import { InboxStore } from '../data/inbox-store';

@Component({
  selector: 'pasal-inbox-page',
  imports: [ConversationList, ConversationThread],
  providers: [InboxStore],
  templateUrl: './inbox-page.html',
  styleUrl: './inbox-page.scss',
})
export class InboxPage {
  protected readonly api = inject(ApiStatus);
  protected readonly store = inject(InboxStore);

  /** From the route. */
  readonly conversationId = input<string>();

  constructor() {
    effect(() => this.store.selectedId.set(this.conversationId()));
  }
}
