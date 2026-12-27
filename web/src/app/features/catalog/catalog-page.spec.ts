import { signal } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FaqEntry, Product } from '../../core/catalog-models';
import { Session } from '../../core/session';
import { CatalogPage } from './catalog-page';

const kurta: Product = { id: 1, name: 'Cotton Kurta', details: 'S to XL', priceNpr: 1500, stock: 24, version: 'v1' };
const hoodie: Product = { id: 2, name: 'Kids Hoodie', details: '', priceNpr: 1250.5, stock: 0, version: 'v1' };
const delivery: FaqEntry = { id: 7, question: 'How much is delivery?', answer: 'Rs 100', version: 'f1' };

describe('CatalogPage', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<CatalogPage>;
  let el: HTMLElement;

  const settle = async () => {
    await new Promise((resolve) => setTimeout(resolve));
    await fixture.whenStable();
  };

  async function open(isOwner = true) {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(),
        { provide: Session, useValue: { isOwner: signal(isOwner) } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(CatalogPage);
    el = fixture.nativeElement;
    document.body.append(el);
    fixture.detectChanges();
    http.expectOne('/api/products').flush([kurta, hoodie]);
    http.expectOne('/api/faq').flush([delivery]);
    await settle();
  }

  afterEach(() => {
    http.verify();
    el.remove();
  });

  const click = async (text: string) => {
    const button = [...el.querySelectorAll('button')].find((b) => (b.ariaLabel ?? b.textContent)?.trim() === text)!;
    button.click();
    await settle();
  };
  const fill = (label: string, value: string) => {
    const field = [...el.querySelectorAll('form label')].find((l) => l.textContent?.trim().startsWith(label))!;
    const box = field.querySelector<HTMLInputElement>('input, textarea')!;
    box.value = value;
    box.dispatchEvent(new Event('input'));
  };
  const alert = () => el.querySelector('form [role="alert"]')?.textContent;

  it('shows the catalog to agents without any way to change it', async () => {
    await open(false);

    expect(el.textContent).toContain('Rs 1,250.5');
    expect(el.textContent).toContain('Out of stock');
    expect(el.textContent).toContain('How much is delivery?');
    expect(el.textContent).toContain('Only the shop owner can change them');
    expect(el.querySelector('button')).toBeNull();
  });

  it('adds a product once its details are complete', async () => {
    await open();
    await click('Add product');
    expect(document.activeElement).toBe(el.querySelector('form input'));

    await click('Save');
    expect(alert()).toContain('Enter a name');
    fill('Name', 'Dhaka Topi');
    fill('Price', '0');
    await settle();
    expect(alert()).toContain('price above 0');
    fill('Price', '650');
    fill('In stock', '1.5');
    await settle();
    expect(alert()).toContain('in stock');
    fill('In stock', '40');
    await click('Save');

    const request = http.expectOne({ method: 'POST', url: '/api/products' });
    expect(request.request.body).toEqual({ name: 'Dhaka Topi', details: '', priceNpr: 650, stock: 40 });
    request.flush(null);
    await new Promise((resolve) => setTimeout(resolve));
    TestBed.tick();
    http.expectOne('/api/products').flush([kurta]);
    await settle();
    expect(el.querySelector('form')).toBeNull();
    expect(document.activeElement?.id).toBe('product-new');
  });

  it('keeps what was typed after a failure, but shows the latest version after a conflict', async () => {
    await open();
    await click('Edit Cotton Kurta');
    fill('Price', '1600');
    await click('Save');
    const save = http.expectOne({ method: 'PUT', url: '/api/products/1' });
    expect(save.request.body).toMatchObject({ priceNpr: 1600, version: 'v1' });
    save.flush(null, { status: 500, statusText: 'Error' });
    await settle();
    expect(alert()).toContain("didn't work");
    expect(el.querySelector<HTMLInputElement>('form input[type="number"]')!.value).toBe('1600');

    await click('Save');
    http.expectOne({ method: 'PUT', url: '/api/products/1' }).flush(null, { status: 409, statusText: 'Conflict' });
    await new Promise((resolve) => setTimeout(resolve));
    TestBed.tick();
    http.expectOne('/api/products').flush([{ ...kurta, priceNpr: 1700, version: 'v2' }]);
    await settle();
    expect(alert()).toContain('Someone changed this');
    expect(el.querySelector<HTMLInputElement>('form input[type="number"]')!.value).toBe('1700');
  });

  it('asks before deleting', async () => {
    await open();
    await click('Edit: How much is delivery?');
    await click('Delete');
    expect(el.textContent).toContain('Delete this question?');
    await click('Yes, delete');
    http.expectOne({ method: 'DELETE', url: '/api/faq/7' }).flush(null);
    await settle();
    expect(el.textContent).toContain('No questions yet');
    expect(document.activeElement?.id).toBe('faq-new');
  });
});
