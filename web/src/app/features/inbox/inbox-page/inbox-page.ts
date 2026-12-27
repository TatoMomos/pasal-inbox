import { Component, inject } from '@angular/core';
import { ApiStatus } from '../../../core/api-status';

@Component({
  selector: 'pasal-inbox-page',
  templateUrl: './inbox-page.html',
  styleUrl: './inbox-page.scss',
})
export class InboxPage {
  protected readonly api = inject(ApiStatus);
}
