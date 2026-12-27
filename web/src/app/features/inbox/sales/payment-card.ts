import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, input } from '@angular/core';
import { Order, Payment, PaymentIssue } from '../data/models';
import { SalesStore } from '../data/sales-store';

/** What the AI read from a payment screenshot, and the agent's decision about it. */
@Component({
  selector: 'pasal-payment-card',
  imports: [DecimalPipe],
  styleUrl: './sales.scss',
  template: `
    <section class="card" aria-label="Payment screenshot">
      <h3>Payment screenshot</h3>
      <dl>
        <dt>Wallet</dt>
        <dd>{{ payment().wallet === 'Esewa' ? 'eSewa' : payment().wallet }}</dd>
        <dt>Amount</dt>
        <dd>{{ payment().amountNpr === null ? 'Not readable' : 'Rs ' + (payment().amountNpr | number) }}</dd>
        <dt>Transaction</dt>
        <dd>{{ payment().transactionId ?? 'Not found' }}</dd>
        @if (payment().paidAt) {
          <dt>Date</dt>
          <dd>{{ payment().paidAt }}</dd>
        }
      </dl>
      <p><a [href]="'/api/images/' + payment().attachmentId" target="_blank" rel="noopener">Open the screenshot</a></p>

      @switch (payment().status) {
        @case ('Verified') { <p class="good">Accepted</p> }
        @case ('Rejected') { <p>Rejected</p> }
        @default {
          @for (issue of payment().issues; track issue) { <p class="warn">{{ issueText(issue) }}</p> }
          <p>Read by AI. Screenshots can be faked, so check that the money is in your account.</p>
          <div class="actions">
            @if (order()) {
              <button type="button" [disabled]="store.busy()" (click)="store.verify(payment())">
                {{ payment().issues.length > 0 ? 'Mark order paid anyway' : 'Money received, mark order paid' }}
              </button>
            }
            <button type="button" class="plain" [disabled]="store.busy()" (click)="store.reject(payment())">Reject</button>
          </div>
        }
      }
    </section>
  `,
})
export class PaymentCard {
  protected readonly store = inject(SalesStore);
  readonly payment = input.required<Payment>();
  readonly orders = input.required<Order[]>();
  protected readonly order = computed(() => this.orders().find((o) => o.id === this.payment().orderId));

  protected issueText(issue: PaymentIssue): string {
    switch (issue) {
      case 'NoOrder':
        return 'No confirmed order is waiting for payment. Confirm the order first.';
      case 'AmountMissing':
        return "The amount couldn't be read.";
      case 'AmountMismatch':
        return `The amount doesn't match the order total of Rs ${this.order()?.total.toLocaleString('en-US')}.`;
      case 'TransactionIdMissing':
        return 'No transaction ID was found.';
      case 'DuplicateTransaction':
        return 'This transaction ID is already on another screenshot.';
      case 'NotCompleted':
        return "The screenshot doesn't say the payment was completed.";
      case 'HardToRead':
        return 'The image is hard to read or may have been edited.';
    }
  }
}
