import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'inbox' },
  {
    path: 'inbox',
    title: 'Inbox · Pasal Inbox',
    loadComponent: () => import('./features/inbox/inbox-page/inbox-page').then((m) => m.InboxPage),
  },
  {
    path: 'inbox/:conversationId',
    title: 'Inbox · Pasal Inbox',
    loadComponent: () => import('./features/inbox/inbox-page/inbox-page').then((m) => m.InboxPage),
  },
  { path: '**', redirectTo: 'inbox' },
];
