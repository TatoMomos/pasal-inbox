import { Component, ElementRef, afterNextRender, inject, input, linkedSignal, output, signal, viewChild } from '@angular/core';
import { FormField, form, maxLength } from '@angular/forms/signals';
import { FaqEntry } from '../../core/catalog-models';
import { CatalogStore, FaqEdit } from './catalog-store';

@Component({
  selector: 'pasal-faq-editor',
  imports: [FormField],
  template: `
    <form novalidate [attr.aria-label]="entry() ? 'Edit question' : 'New question'" (submit)="save($event)">
      <label>Question <input #first type="text" [formField]="editor.question"></label>
      <label>Answer <textarea rows="3" [formField]="editor.answer"></textarea></label>
      <p class="problem" role="alert">{{ (incomplete() && 'Enter a question and an answer.') || store.error() }}</p>
      <div class="actions">
        <button type="submit" [disabled]="store.busy()">Save</button>
        <button type="button" class="plain" (click)="closed.emit()">Cancel</button>
        @if (entry(); as e) {
          @if (deleting()) {
            <span>Delete this question?</span>
            <button type="button" class="danger" [disabled]="store.busy()" (click)="remove(e)">Yes, delete</button>
            <button type="button" class="plain" (click)="deleting.set(false)">Keep</button>
          } @else {
            <button type="button" class="plain" (click)="deleting.set(true)">Delete</button>
          }
        }
      </div>
    </form>
  `,
  styleUrl: './catalog.scss',
})
export class FaqEditor {
  protected readonly store = inject(CatalogStore);
  private readonly first = viewChild.required<ElementRef<HTMLElement>>('first');

  /** Undefined for a new question. */
  readonly entry = input<FaqEntry>();
  readonly closed = output();
  readonly deleted = output();

  private readonly model = linkedSignal<FaqEdit>(() => ({
    question: this.entry()?.question ?? '',
    answer: this.entry()?.answer ?? '',
  }));
  protected readonly editor = form(this.model, (path) => {
    maxLength(path.question, 500);
    maxLength(path.answer, 1000);
  });
  protected readonly incomplete = signal(false);
  protected readonly deleting = signal(false);

  constructor() {
    this.store.error.set(undefined);
    afterNextRender(() => this.first().nativeElement.focus());
  }

  protected async save(event: Event): Promise<void> {
    event.preventDefault();
    const { question, answer } = this.model();
    this.incomplete.set(!question.trim() || !answer.trim());
    if (!this.incomplete() && (await this.store.saveFaq(this.entry(), this.model()))) this.closed.emit();
  }

  protected async remove(entry: FaqEntry): Promise<void> {
    if (await this.store.deleteFaq(entry)) this.deleted.emit();
  }
}
