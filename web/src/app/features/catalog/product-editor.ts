import { Component, ElementRef, afterNextRender, computed, inject, input, linkedSignal, output, signal, viewChild } from '@angular/core';
import { FormField, form, maxLength } from '@angular/forms/signals';
import { Product } from '../../core/catalog-models';
import { CatalogStore, ProductEdit } from './catalog-store';

@Component({
  selector: 'pasal-product-editor',
  imports: [FormField],
  template: `
    <form novalidate [attr.aria-label]="product() ? 'Edit ' + product()!.name : 'New product'" (submit)="save($event)">
      <label>Name <input #first type="text" [formField]="editor.name"></label>
      <label>Details
        <textarea rows="2" placeholder="Sizes, colours, material" [formField]="editor.details"></textarea>
      </label>
      <div class="pair">
        <label>Price (Rs) <input type="number" step="any" [formField]="editor.priceNpr"></label>
        <label>In stock <input type="number" step="1" [formField]="editor.stock"></label>
      </div>
      <p class="problem" role="alert">{{ (tried() && problem()) || store.error() }}</p>
      <div class="actions">
        <button type="submit" [disabled]="store.busy()">Save</button>
        <button type="button" class="plain" (click)="closed.emit()">Cancel</button>
        @if (product(); as p) {
          @if (deleting()) {
            <span>Delete {{ p.name }}?</span>
            <button type="button" class="danger" [disabled]="store.busy()" (click)="remove(p)">Yes, delete</button>
            <button type="button" class="plain" (click)="deleting.set(false)">Keep</button>
          } @else {
            <button type="button" class="plain" (click)="deleting.set(true)">Delete</button>
          }
        }
      </div>
    </form>
  `,
  styleUrl: './catalog.scss',
})
export class ProductEditor {
  protected readonly store = inject(CatalogStore);
  private readonly first = viewChild.required<ElementRef<HTMLElement>>('first');

  /** Undefined for a new product. */
  readonly product = input<Product>();
  readonly closed = output();
  readonly deleted = output();

  private readonly model = linkedSignal<ProductEdit>(() => {
    const p = this.product();
    return { name: p?.name ?? '', details: p?.details ?? '', priceNpr: p?.priceNpr ?? NaN, stock: p?.stock ?? NaN };
  });
  protected readonly editor = form(this.model, (path) => {
    maxLength(path.name, 200);
    maxLength(path.details, 1000);
  });
  protected readonly tried = signal(false);
  protected readonly deleting = signal(false);

  protected readonly problem = computed(() => {
    const { name, priceNpr, stock } = this.model();
    if (!name.trim()) return 'Enter a name.';
    if (!(priceNpr > 0 && priceNpr <= 1_000_000) || Number(priceNpr.toFixed(2)) !== priceNpr) {
      return 'Enter a price above 0, with at most 2 decimals.';
    }
    if (!(Number.isInteger(stock) && stock >= 0 && stock <= 100_000)) return 'Enter how many are in stock, or 0.';
    return '';
  });

  constructor() {
    this.store.error.set(undefined);
    afterNextRender(() => this.first().nativeElement.focus());
  }

  protected async save(event: Event): Promise<void> {
    event.preventDefault();
    this.tried.set(true);
    if (!this.problem() && (await this.store.saveProduct(this.product(), this.model()))) this.closed.emit();
  }

  protected async remove(product: Product): Promise<void> {
    if (await this.store.deleteProduct(product)) this.deleted.emit();
  }
}
