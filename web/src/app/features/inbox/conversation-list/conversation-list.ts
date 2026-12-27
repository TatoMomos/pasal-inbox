import { DatePipe } from '@angular/common';
import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Conversation, MessageCategory } from '../data/models';

@Component({
  selector: 'pasal-conversation-list',
  imports: [DatePipe, RouterLink],
  styleUrl: './conversation-list.scss',
  template: `
    <ul>
      @for (c of conversations(); track c.id) {
        <li>
          <a
            [routerLink]="['/inbox', c.id]"
            [class.selected]="c.id === selectedId()"
            [attr.aria-current]="c.id === selectedId() ? 'true' : null"
          >
            <span class="row">
              <span class="name" [class.unread]="c.unreadCount > 0">{{ c.customerName }}</span>
              <time [attr.datetime]="c.lastMessageAt">{{ c.lastMessageAt | date: 'MMM d, HH:mm' }}</time>
            </span>
            <span class="row">
              <span class="preview">{{ c.lastMessagePreview }}</span>
              @if (c.unreadCount > 0) {
                <span class="badge">{{ c.unreadCount }}<span class="visually-hidden"> unread</span></span>
              }
            </span>
            <span class="labels">
              <span class="channel">{{ c.channel }}</span>
              @if (c.category) {
                <span class="label">{{ labels[c.category] }}{{ c.categoryConfidence === 'Low' ? '?' : '' }}</span>
              }
              @if (c.isUrgent) {
                <span class="label urgent">Urgent</span>
              }
            </span>
          </a>
        </li>
      }
    </ul>
  `,
})
export class ConversationList {
  protected readonly labels: Record<MessageCategory, string> = {
    Order: 'Order',
    PriceQuestion: 'Price or product',
    DeliveryQuestion: 'Delivery',
    Complaint: 'Complaint',
    Spam: 'Spam',
    Other: 'Other',
  };

  readonly conversations = input.required<Conversation[]>();
  readonly selectedId = input<string>();
}
