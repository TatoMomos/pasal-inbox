import { DecimalPipe } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { InboxStore } from '../data/inbox-store';
import { OrderStatus } from '../data/models';
import { SalesStore } from '../data/sales-store';
import { OrderEditor } from './order-editor';
import { PaymentCard } from './payment-card';

@Component({
  selector: 'pasal-sales-panel',
  imports: [DecimalPipe, OrderEditor, PaymentCard],
  templateUrl: './sales-panel.html',
  styleUrl: './sales.scss',
})
export class SalesPanel {
  protected readonly inbox = inject(InboxStore);
  protected readonly store = inject(SalesStore);

  protected readonly statusLabels: Record<OrderStatus, string> = {
    Draft: 'Draft',
    AwaitingPayment: 'Waiting for payment',
    ToDispatch: 'To dispatch',
    Dispatched: 'Dispatched',
    Cancelled: 'Cancelled',
  };
  protected readonly placed = computed(() => this.store.sales()?.orders.filter((o) => o.status !== 'Draft') ?? []);
}
