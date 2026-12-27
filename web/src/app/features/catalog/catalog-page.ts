import { DecimalPipe } from '@angular/common';
import { Component, Injector, afterNextRender, inject, signal } from '@angular/core';
import { Session } from '../../core/session';
import { CatalogStore } from './catalog-store';
import { FaqEditor } from './faq-editor';
import { ProductEditor } from './product-editor';

@Component({
  selector: 'pasal-catalog-page',
  imports: [DecimalPipe, FaqEditor, ProductEditor],
  providers: [CatalogStore],
  templateUrl: './catalog-page.html',
  styleUrl: './catalog.scss',
})
export class CatalogPage {
  protected readonly store = inject(CatalogStore);
  protected readonly isOwner = inject(Session).isOwner;
  private readonly injector = inject(Injector);

  /** The id of the button that opened the editor, such as "product-3" or "faq-new". One is open at a time. */
  protected readonly editing = signal<string | undefined>(undefined);

  /** Keyboard users continue at the button that opened the editor, or at `focus` when that one is going away. */
  protected close(focus = this.editing()): void {
    this.editing.set(undefined);
    afterNextRender(() => document.getElementById(focus ?? '')?.focus(), { injector: this.injector });
  }
}
