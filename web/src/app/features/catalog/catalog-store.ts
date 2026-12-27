import { HttpClient, HttpErrorResponse, httpResource } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, firstValueFrom } from 'rxjs';
import { FaqEntry, Product } from '../../core/catalog-models';
import { lastValue, refresher } from '../../core/resources';

export type ProductEdit = Omit<Product, 'id' | 'version'>;
export type FaqEdit = Omit<FaqEntry, 'id' | 'version'>;

/** Products and common questions. Provided by the catalog page. */
@Injectable()
export class CatalogStore {
  private readonly http = inject(HttpClient);
  private readonly productsResource = httpResource<Product[]>(() => '/api/products');
  private readonly faqResource = httpResource<FaqEntry[]>(() => '/api/faq');

  readonly products = lastValue(this.productsResource);
  readonly faq = lastValue(this.faqResource);
  readonly failed = computed(() => !!this.productsResource.error() || !!this.faqResource.error());

  readonly busy = signal(false);
  readonly error = signal<string | undefined>(undefined);

  private readonly refreshProducts = refresher(this.productsResource);
  private readonly refreshFaq = refresher(this.faqResource);

  saveProduct(product: Product | undefined, edit: ProductEdit): Promise<boolean> {
    return this.run(this.save('/api/products', product, edit), this.refreshProducts);
  }

  deleteProduct(product: Product): Promise<boolean> {
    return this.run(this.http.delete(`/api/products/${product.id}`), this.refreshProducts, () =>
      this.productsResource.update((all) => all?.filter((p) => p.id !== product.id)),
    );
  }

  saveFaq(entry: FaqEntry | undefined, edit: FaqEdit): Promise<boolean> {
    return this.run(this.save('/api/faq', entry, edit), this.refreshFaq);
  }

  deleteFaq(entry: FaqEntry): Promise<boolean> {
    return this.run(this.http.delete(`/api/faq/${entry.id}`), this.refreshFaq, () =>
      this.faqResource.update((all) => all?.filter((f) => f.id !== entry.id)),
    );
  }

  private save(url: string, current: { id: number; version: string } | undefined, edit: object): Observable<unknown> {
    return current ? this.http.put(`${url}/${current.id}`, { ...edit, version: current.version }) : this.http.post(url, edit);
  }

  /** True when it worked. Reloads the list unless `done` updates it. After most failures the list isn't reloaded, so that what was typed stays. */
  private async run(request: Observable<unknown>, refresh: () => void, done = refresh): Promise<boolean> {
    if (this.busy()) return false;
    this.busy.set(true);
    this.error.set(undefined);
    try {
      await firstValueFrom(request);
      done();
      return true;
    } catch (error) {
      const status = error instanceof HttpErrorResponse ? error.status : 0;
      this.error.set(messageFor(status));
      if (status === 404 || status === 409) refresh();
      return false;
    } finally {
      this.busy.set(false);
    }
  }
}

function messageFor(status: number): string {
  switch (status) {
    case 400:
      return 'Some of these details are not valid. Check them and try again.';
    case 403:
      return 'Only the shop owner can change the catalog.';
    case 404:
      return 'Someone already deleted this.';
    case 409:
      return 'Someone changed this in the meantime. The latest version is shown now, so make your change again.';
    case 422:
      return 'The catalog is full. Delete something you no longer need first.';
    default:
      return "That didn't work. Try again.";
  }
}
