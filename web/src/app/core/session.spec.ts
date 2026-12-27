import { Component } from '@angular/core';
import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { App } from '../app';
import { LoginPage } from '../features/login/login-page';
import { sessionInterceptor, signedInGuard } from './session';

@Component({ template: 'inbox page' })
class FakeInbox {}

const denied = { status: 401, statusText: 'Unauthorized' };
const down = { status: 504, statusText: 'Gateway Timeout' };

describe('Login', () => {
  let http: HttpTestingController;
  let router: Router;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([sessionInterceptor])),
        provideHttpClientTesting(),
        provideRouter(
          [
            { path: 'login', component: LoginPage },
            { path: 'inbox/:id', component: FakeInbox, canActivate: [signedInGuard] },
          ],
          withComponentInputBinding(),
        ),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  afterEach(() => http.verify());

  const tick = () => new Promise((resolve) => setTimeout(resolve));

  /** Opens a page in the whole app and answers the "who is signed in" request. */
  async function open(url: string, answer: (request: ReturnType<HttpTestingController['expectOne']>) => void) {
    const fixture = TestBed.createComponent(App);
    const navigation = router.navigateByUrl(url);
    await tick();
    answer(http.expectOne('/api/session'));
    await navigation;
    await fixture.whenStable();
    return { el: fixture.nativeElement as HTMLElement, settle: () => fixture.whenStable() };
  }

  const fill = (el: HTMLElement, id: string, value: string) => {
    const box = el.querySelector<HTMLInputElement>(`#${id}`)!;
    box.value = value;
    box.dispatchEvent(new Event('input'));
  };
  const submit = async (el: HTMLElement) => {
    el.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    await tick();
  };

  it('asks visitors to sign in, then returns them to the page they wanted', async () => {
    const { el, settle } = await open('/inbox/c1', (r) => r.flush(null, denied));
    expect(router.url).toBe('/login?returnTo=%2Finbox%2Fc1');
    expect(el.querySelector('nav')).toBeNull();

    fill(el, 'email', ' me@shop.test ');
    fill(el, 'password', 'secret words here');
    await submit(el);
    const request = http.expectOne({ method: 'POST', url: '/api/session' });
    expect(request.request.body).toEqual({ email: 'me@shop.test', password: 'secret words here' });
    request.flush({ email: 'me@shop.test' });
    await tick();
    await settle();

    expect(router.url).toBe('/inbox/c1');
    expect(el.querySelector('.account')?.textContent).toContain('me@shop.test');
  });

  it.each([
    [401, 'Wrong email or password'],
    [429, 'Too many tries'],
    [504, "Can't reach the server"],
  ])('explains a refused sign-in (%i)', async (status, text) => {
    const { el } = await open('/inbox/c1', (r) => r.flush(null, denied));
    await submit(el);
    expect(el.querySelector('.problem')?.textContent).toContain('Enter your email');

    fill(el, 'email', 'me@shop.test');
    fill(el, 'password', 'wrong');
    await submit(el);
    http.expectOne('/api/session').flush(null, { status, statusText: 'No' });
    await tick();
    await tick();
    expect(el.querySelector('.problem')?.textContent).toContain(text);
    expect(router.url).toContain('/login');
  });

  it('goes back to the login page when the session ends', async () => {
    await open('/inbox/c1', (r) => r.flush({ email: 'me@shop.test' }));
    TestBed.inject(HttpClient).get('/api/conversations').subscribe({ error: () => undefined });
    http.expectOne('/api/conversations').flush(null, denied);
    await tick();

    expect(router.url).toBe('/login?returnTo=%2Finbox%2Fc1');
  });

  it('opens the page when the API is down, so the page can say so', async () => {
    const { el } = await open('/inbox/c1', (r) => r.flush(null, down));
    expect(el.textContent).toContain('inbox page');
  });

  it('signs out, and says when that did not work', async () => {
    const { el, settle } = await open('/inbox/c1', (r) => r.flush({ email: 'me@shop.test' }));
    const button = el.querySelector<HTMLButtonElement>('.account button')!;

    button.click();
    http.expectOne({ method: 'DELETE', url: '/api/session' }).flush(null, down);
    await tick();
    await settle();
    expect(el.querySelector('.account')?.textContent).toContain("Couldn't sign out");
    expect(router.url).toBe('/inbox/c1');

    button.click();
    http.expectOne({ method: 'DELETE', url: '/api/session' }).flush(null);
    await tick();
    await settle();
    expect(router.url).toBe('/login');
    expect(el.querySelector('.account')).toBeNull();
  });
});
