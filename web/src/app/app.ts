import { Component, DOCUMENT, DestroyRef, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { Session } from './core/session';

@Component({
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  selector: 'pasal-root',
  styleUrl: './app.scss',
  templateUrl: './app.html',
})
export class App {
  protected readonly session = inject(Session);
  /** The hosted demo sleeps when nobody uses it, and its database takes about a minute to wake up. */
  protected readonly slowStart = signal(false);
  protected readonly signOutFailed = signal(false);

  private readonly document = inject(DOCUMENT);
  protected readonly restart = signal<'idle' | 'busy' | 'tooMany' | 'failed'>('idle');

  constructor() {
    const timer = setTimeout(() => this.slowStart.set(true), 2500);
    inject(DestroyRef).onDestroy(() => clearTimeout(timer));
  }

  protected async startOver(): Promise<void> {
    if (this.restart() === 'busy') return;
    this.restart.set('busy');
    const result = await this.session.startDemo();
    // A full page load, so that nothing from the old visit stays open.
    if (result === 'ok') this.document.location.assign('/inbox');
    else this.restart.set(result);
  }

  protected async signOut(): Promise<void> {
    this.signOutFailed.set(!(await this.session.signOut()));
  }
}
