import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { FormField, form } from '@angular/forms/signals';
import { Router } from '@angular/router';
import { Session, SignInResult } from '../../core/session';

@Component({
  selector: 'pasal-login-page',
  imports: [FormField],
  templateUrl: './login-page.html',
  styleUrl: './login-page.scss',
})
export class LoginPage {
  private readonly session = inject(Session);
  private readonly router = inject(Router);

  /** From the query string: the page the agent was on before. */
  readonly returnTo = input<string>();

  private readonly details = signal({ email: '', password: '' });
  protected readonly loginForm = form(this.details);
  protected readonly busy = signal(false);
  protected readonly problem = signal<Exclude<SignInResult, 'ok'> | 'incomplete' | undefined>(undefined);

  private readonly demo = httpResource<{ enabled: boolean }>(() => '/api/demo');
  protected readonly demoEnabled = computed(() => this.demo.hasValue() && this.demo.value().enabled);

  protected async tryDemo(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.problem.set(undefined);
    const result = await this.session.startDemo();
    this.busy.set(false);
    if (result === 'ok') {
      await this.router.navigateByUrl('/inbox', { replaceUrl: true });
    } else {
      this.problem.set(result);
    }
  }

  protected async submit(event: Event): Promise<void> {
    event.preventDefault();
    if (this.busy()) return;
    const { email, password } = this.details();
    if (!email.trim() || !password) {
      this.problem.set('incomplete');
      return;
    }

    this.busy.set(true);
    this.problem.set(undefined);
    const result = await this.session.signIn(email.trim(), password);
    this.busy.set(false);
    if (result === 'ok') {
      await this.router.navigateByUrl(this.returnTo() ?? '/inbox', { replaceUrl: true });
    } else {
      this.problem.set(result);
    }
  }
}
