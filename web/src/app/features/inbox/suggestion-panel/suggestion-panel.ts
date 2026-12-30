import { Component, computed, input, output } from '@angular/core';
import { Suggestion, SuggestionState } from '../data/models';

/** An AI draft. "Use" only copies it into the reply box; the agent still has to send it. */
@Component({
  selector: 'pasal-suggestion-panel',
  styleUrl: './suggestion-panel.scss',
  template: `
    <section aria-label="AI suggestion">
      @switch (state().kind) {
        @case ('loading') {
          <p role="status">AI is drafting a reply…</p>
        }
        @case ('failed') {
          @if (limitReached()) {
            <p role="status">The demo has no AI answer for this message. The suggested customer messages still work, and you can write your own reply.</p>
          } @else {
            <p role="status">The AI couldn't draft a reply.</p>
            <button type="button" (click)="suggest.emit()">Try again</button>
          }
        }
        @case ('none') {
          <button type="button" (click)="suggest.emit()">Suggest a reply with AI</button>
        }
      }
      @if (ready(state()); as s) {
        <h3>{{ s.isSaved ? 'Example of an AI reply, saved for the demo' : 'Written by AI' }}</h3>
        <p class="text">{{ s.text }}</p>
        @if (s.needsCheck) {
          <p class="check">Check this before sending: your catalog and FAQ may not cover all of it.</p>
        }
        @if (s.sources.length > 0) {
          <p class="sources">Based on: {{ s.sources.join(' · ') }}</p>
        }
        <button type="button" [disabled]="busy()" (click)="use.emit(s)">
          {{ replacesDraft() ? 'Replace my text with this' : 'Use this reply' }}
        </button>
        <button type="button" [disabled]="busy()" (click)="discard.emit(s)">Discard</button>
      }
    </section>
  `,
})
export class SuggestionPanel {
  readonly state = input.required<SuggestionState>();
  readonly replacesDraft = input(false);
  readonly busy = input(false);
  readonly use = output<Suggestion>();
  readonly discard = output<Suggestion>();
  readonly suggest = output<void>();

  protected readonly limitReached = computed(() => {
    const state = this.state();
    return state.kind === 'failed' && !!state.limitReached;
  });

  protected ready(state: SuggestionState): Suggestion | undefined {
    return state.kind === 'ready' ? state.suggestion : undefined;
  }
}
