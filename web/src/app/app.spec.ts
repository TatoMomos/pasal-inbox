import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { provideRouter } from '@angular/router';
import { App } from './app';
import { Session } from './core/session';

describe('App', () => {
  it('renders the shell with brand and main navigation', async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideRouter([]), { provide: Session, useValue: { email: signal('me@shop.test'), isDemo: signal(false), loading: signal(false) } }],
    }).compileComponents();

    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;

    expect(el.querySelector('.brand')?.textContent).toContain('Pasal Inbox');
    expect(el.querySelector('nav a')?.getAttribute('href')).toBe('/inbox');
  });
});
