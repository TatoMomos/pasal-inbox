import { HttpClient, HttpErrorResponse, httpResource } from '@angular/common/http';
import { Injectable, computed, inject, linkedSignal } from '@angular/core';
import { Observable } from 'rxjs';
import { Product } from '../../../core/catalog-models';
import { lastValue, refresher } from '../../../core/resources';
import { InboxStore } from './inbox-store';
import { Order, OrderAction, OrderEdit, Payment, Sales } from './models';

/** Orders and payments of the open conversation. */
@Injectable()
export class SalesStore {
  private readonly http = inject(HttpClient);
  private readonly inbox = inject(InboxStore);

  private readonly salesResource = httpResource<Sales>(() => {
    const id = this.inbox.selectedId();
    return id ? `/api/conversations/${id}/sales` : undefined;
  });
  readonly sales = lastValue(this.salesResource);
  readonly failed = computed(() => !!this.salesResource.error());
  readonly draft = computed(() => this.sales()?.orders.find((o) => o.status === 'Draft'));

  // Only needed for picking products in a draft. A boolean, so that live updates don't load them again.
  private readonly hasDraft = computed(() => !!this.draft());
  private readonly productsResource = httpResource<Product[]>(() => (this.hasDraft() ? '/api/products' : undefined));
  private readonly loadedProducts = lastValue(this.productsResource);
  readonly products = computed(() => this.loadedProducts() ?? []);

  // Busy and error states belong to the conversation they happened in.
  private readonly action = linkedSignal<string | undefined, { busy: boolean; error?: string }>({
    source: this.inbox.selectedId,
    computation: () => ({ busy: false }),
  });
  readonly busy = computed(() => this.action().busy);
  readonly error = computed(() => this.action().error);

  readonly refresh = refresher(this.salesResource);

  startDraft(useAi: boolean): void {
    this.run(this.http.post(`/api/conversations/${this.inbox.selectedId()}/orders/draft`, { useAi }));
  }

  save(order: Order, edit: OrderEdit): void {
    this.run(this.http.put(`/api/orders/${order.id}`, edit));
  }

  act(order: Order, action: OrderAction): void {
    this.run(this.http.post(`/api/orders/${order.id}/action`, { version: order.version, action }));
  }

  verify(payment: Payment): void {
    this.run(
      this.http.post(`/api/payments/${payment.id}/verify`, { orderId: payment.orderId, acceptedIssues: payment.issues }),
    );
  }

  reject(payment: Payment): void {
    this.run(this.http.post(`/api/payments/${payment.id}/reject`, null));
  }

  private run(request: Observable<unknown>): void {
    if (this.busy()) return;
    const conversationId = this.inbox.selectedId();
    const finish = (error?: string) => {
      if (this.inbox.selectedId() !== conversationId) return;
      this.action.set({ busy: false, error });
      this.refresh();
    };
    this.action.set({ busy: true });
    request.subscribe({ next: () => finish(), error: (e: HttpErrorResponse) => finish(messageFor(e.status)) });
  }
}

function messageFor(status: number): string {
  switch (status) {
    case 400:
      return 'Some of these details are not valid. Check them and try again.';
    case 409:
      return 'Someone changed this in the meantime. Check the latest version and try again.';
    case 422:
      return 'Something about this payment changed. Check it again before accepting it.';
    case 429:
      return "The demo's AI limit is used up for today. You can fill in the order by hand.";
    case 503:
      return "The AI couldn't read the order. Try again, or fill it in by hand.";
    default:
      return "That didn't work. Try again.";
  }
}
