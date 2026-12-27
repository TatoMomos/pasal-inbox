import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, input, linkedSignal } from '@angular/core';
import { FormField, form, max, maxLength, min, applyEach } from '@angular/forms/signals';
import { Order, OrderDetail } from '../data/models';
import { SalesStore } from '../data/sales-store';

interface LineModel {
  productId: string;
  quantity: number;
  options: string;
}

interface OrderModel {
  lines: LineModel[];
  customerName: string;
  phone: string;
  address: string;
  deliveryFee: number;
}

const toModel = (o: Order): OrderModel => ({
  lines: o.lines.map((l) => ({ productId: String(l.productId), quantity: l.quantity, options: l.options })),
  customerName: o.customerName,
  phone: o.phone,
  address: o.address,
  deliveryFee: o.deliveryFee,
});

/** Edits a draft order. Nothing is confirmed until the agent saves it and presses a confirm button. */
@Component({
  selector: 'pasal-order-editor',
  imports: [DecimalPipe, FormField],
  templateUrl: './order-editor.html',
  styleUrl: './sales.scss',
})
export class OrderEditor {
  protected readonly store = inject(SalesStore);
  readonly order = input.required<Order>();

  protected readonly missingLabels: Record<OrderDetail, string> = {
    Items: 'items',
    CustomerName: 'name',
    Phone: 'phone number',
    Address: 'address',
  };

  // Live updates reload the order often. Only a new version may replace what the agent is typing.
  private readonly saved = linkedSignal<Order, Order>({
    source: this.order,
    computation: (order, previous) =>
      previous && previous.value.id === order.id && previous.value.version === order.version ? previous.value : order,
  });
  private readonly model = linkedSignal(() => toModel(this.saved()));

  protected readonly orderForm = form(this.model, (path) => {
    applyEach(path.lines, (line) => {
      min(line.quantity, 1);
      max(line.quantity, 999);
      maxLength(line.options, 500);
    });
    maxLength(path.customerName, 500);
    maxLength(path.phone, 500);
    maxLength(path.address, 500);
    min(path.deliveryFee, 0);
    max(path.deliveryFee, 100000);
  });

  protected readonly dirty = computed(() => JSON.stringify(this.model()) !== JSON.stringify(toModel(this.saved())));
  protected readonly canSave = computed(
    () =>
      !this.store.busy() &&
      this.dirty() &&
      this.orderForm().valid() &&
      Number.isFinite(this.model().deliveryFee) &&
      this.model().lines.every((l) => Number.isInteger(l.quantity)),
  );
  protected readonly canConfirm = computed(() => !this.store.busy() && !this.dirty() && this.order().missing.length === 0);
  protected readonly missing = computed(() => this.order().missing.map((m) => this.missingLabels[m]).join(', '));
  protected readonly outOfStock = computed(() => [
    ...new Set(this.order().lines.filter((l) => !l.inStock).map((l) => l.productName)),
  ]);

  protected addLine(): void {
    const first = this.store.products()[0];
    if (!first) return;
    this.model.update((m) => ({ ...m, lines: [...m.lines, { productId: String(first.id), quantity: 1, options: '' }] }));
  }

  protected removeLine(index: number): void {
    this.model.update((m) => ({ ...m, lines: m.lines.filter((_, i) => i !== index) }));
  }

  protected save(event: Event): void {
    event.preventDefault();
    if (!this.canSave()) return;
    const m = this.model();
    this.store.save(this.order(), {
      ...m,
      version: this.order().version,
      lines: m.lines.map((l) => ({ productId: Number(l.productId), quantity: l.quantity, options: l.options })),
    });
  }
}
