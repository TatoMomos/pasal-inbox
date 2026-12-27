import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { InboxPage } from './inbox-page';

describe('InboxPage', () => {
  async function render(health: { body: string; status: number }) {
    await TestBed.configureTestingModule({
      imports: [InboxPage],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    const fixture = TestBed.createComponent(InboxPage);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController)
      .expectOne('/health')
      .flush(health.body, { status: health.status, statusText: health.status === 200 ? 'OK' : 'Error' });
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  it('shows the empty state and a connected API', async () => {
    const el = await render({ body: 'Healthy', status: 200 });

    expect(el.querySelector('h1')?.textContent).toContain('Inbox');
    expect(el.textContent).toContain('No conversations yet');
    expect(el.querySelector('[role="status"]')?.textContent).toContain('connected');
  });

  it('tells the user how to start the API when it is down', async () => {
    const el = await render({ body: 'down', status: 503 });

    expect(el.querySelector('[role="status"]')?.textContent).toContain('docker compose up');
  });
});
