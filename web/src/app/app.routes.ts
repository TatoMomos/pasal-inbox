import { Routes } from '@angular/router';
import { signedInGuard } from './core/session';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'inbox' },
  {
    path: 'login',
    title: 'Sign in · Pasal Inbox',
    loadComponent: () => import('./features/login/login-page').then((m) => m.LoginPage),
  },
  {
    path: 'inbox',
    title: 'Inbox · Pasal Inbox',
    canActivate: [signedInGuard],
    loadComponent: () => import('./features/inbox/inbox-page/inbox-page').then((m) => m.InboxPage),
  },
  {
    path: 'inbox/:conversationId',
    title: 'Inbox · Pasal Inbox',
    canActivate: [signedInGuard],
    loadComponent: () => import('./features/inbox/inbox-page/inbox-page').then((m) => m.InboxPage),
  },
  {
    path: 'catalog',
    title: 'Catalog · Pasal Inbox',
    canActivate: [signedInGuard],
    loadComponent: () => import('./features/catalog/catalog-page').then((m) => m.CatalogPage),
  },
  { path: '**', redirectTo: 'inbox' },
];
