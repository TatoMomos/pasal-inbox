import { HttpClient, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { Service, computed, inject, signal } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, firstValueFrom, throwError } from 'rxjs';

const SESSION_URL = '/api/session';
const DEMO_URL = '/api/demo/session';

interface Agent {
  email: string;
  isOwner: boolean;
  /** A visitor trying the demo, without an account. */
  isDemo?: boolean;
}

export type SignInResult = 'ok' | 'refused' | 'tooMany' | 'failed';

/** Who is signed in. The login itself is a cookie that scripts can't read. */
@Service()
export class Session {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);

  /** Undefined until the API has answered, null when nobody is signed in. */
  private readonly current = signal<Agent | null | undefined>(undefined);
  readonly email = computed(() => {
    const agent = this.current();
    return agent ? agent.email : agent;
  });
  /** Decides what to show. The API checks it again on every change. */
  readonly isOwner = computed(() => !!this.current()?.isOwner);

  readonly isDemo = computed(() => !!this.current()?.isDemo);

  private readonly asking = signal(false);
  readonly loading = this.asking.asReadonly();

  /** Asks the API who is signed in. Changes nothing when the API can't be reached. */
  async load(): Promise<void> {
    this.asking.set(true);
    try {
      this.current.set(await firstValueFrom(this.http.get<Agent>(SESSION_URL)));
    } catch (error) {
      if (statusOf(error) === 401) this.current.set(null);
    } finally {
      this.asking.set(false);
    }
  }

  /** For when something else failed and an ended session could be the reason. */
  async check(): Promise<void> {
    await this.load();
    if (this.current() === null) this.goToLogin();
  }

  async signIn(email: string, password: string): Promise<SignInResult> {
    try {
      this.current.set(await firstValueFrom(this.http.post<Agent>(SESSION_URL, { email, password })));
      return 'ok';
    } catch (error) {
      const status = statusOf(error);
      return status === 401 ? 'refused' : status === 429 ? 'tooMany' : 'failed';
    }
  }

  /** Starts a new visit with fresh conversations, also when one is already open. */
  async startDemo(): Promise<Exclude<SignInResult, 'refused'>> {
    try {
      this.current.set(await firstValueFrom(this.http.post<Agent>(DEMO_URL, null)));
      return 'ok';
    } catch (error) {
      return statusOf(error) === 429 ? 'tooMany' : 'failed';
    }
  }

  /** False when the API couldn't be reached, because the session is then still open. */
  async signOut(): Promise<boolean> {
    try {
      await firstValueFrom(this.http.delete(SESSION_URL));
    } catch {
      return false;
    }
    this.current.set(null);
    await this.router.navigateByUrl('/login');
    return true;
  }

  /** The API refused a request because the session is over. */
  ended(): void {
    this.current.set(null);
    this.goToLogin();
  }

  private goToLogin(): void {
    if (!this.router.url.startsWith('/login')) {
      void this.router.navigate(['/login'], { queryParams: { returnTo: this.router.url } });
    }
  }
}

function statusOf(error: unknown): number | undefined {
  return error instanceof HttpErrorResponse ? error.status : undefined;
}

export const sessionInterceptor: HttpInterceptorFn = (request, next) => {
  const session = inject(Session);
  return next(request).pipe(
    catchError((error: unknown) => {
      if (statusOf(error) === 401 && request.url !== SESSION_URL) session.ended();
      return throwError(() => error);
    }),
  );
};

/** Lets the page open when the API is down: it says so itself, and has nothing to show without the API. */
export const signedInGuard: CanActivateFn = async (_, state) => {
  const session = inject(Session);
  const router = inject(Router);
  if (!session.email()) await session.load();
  return session.email() === null ? router.createUrlTree(['/login'], { queryParams: { returnTo: state.url } }) : true;
};
