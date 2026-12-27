import { Component, effect, inject, input } from '@angular/core';
import { ApiStatus } from '../../../core/api-status';
import { Session } from '../../../core/session';
import { ConversationList } from '../conversation-list/conversation-list';
import { ConversationThread } from '../conversation-thread/conversation-thread';
import { InboxStore } from '../data/inbox-store';
import { SalesStore } from '../data/sales-store';
import { CustomerSimulator } from '../customer-simulator/customer-simulator';
import { SalesPanel } from '../sales/sales-panel';

@Component({
  selector: 'pasal-inbox-page',
  imports: [ConversationList, ConversationThread, CustomerSimulator, SalesPanel],
  providers: [InboxStore, SalesStore],
  templateUrl: './inbox-page.html',
  styleUrl: './inbox-page.scss',
})
export class InboxPage {
  protected readonly session = inject(Session);
  protected readonly api = inject(ApiStatus);
  protected readonly store = inject(InboxStore);

  /** From the route. */
  readonly conversationId = input<string>();

  constructor() {
    const sales = inject(SalesStore);
    this.store.onConversationChanged(() => sales.refresh());
    effect(() => this.store.selectedId.set(this.conversationId()));
  }
}
