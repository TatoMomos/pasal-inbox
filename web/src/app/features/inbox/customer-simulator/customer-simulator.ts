import { HttpClient, HttpErrorResponse, httpResource } from '@angular/common/http';
import { Component, computed, inject, linkedSignal } from '@angular/core';
import { FormField, form, maxLength } from '@angular/forms/signals';
import { lastValue } from '../../../core/resources';
import { InboxStore } from '../data/inbox-store';

interface Line {
  text: string;
  isReceipt: boolean;
}

/** Demo only: lets the visitor write as the customer of the open conversation. */
@Component({
  selector: 'pasal-customer-simulator',
  imports: [FormField],
  templateUrl: './customer-simulator.html',
  styleUrl: './customer-simulator.scss',
})
export class CustomerSimulator {
  private readonly http = inject(HttpClient);
  private readonly inbox = inject(InboxStore);

  private readonly script = lastValue(httpResource<{ name: string; lines: Line[] }[]>(() => '/api/demo/script'));
  private readonly demo = lastValue(httpResource<{ realAi: boolean }>(() => '/api/demo'));
  /** Undefined until the API has answered. */
  protected readonly realAi = computed(() => this.demo()?.realAi);
  protected readonly customer = computed(() => this.inbox.selected()?.customerName);

  /** What this customer hasn't said yet. */
  protected readonly lines = computed(() => {
    const said = new Set(this.inbox.messages()?.filter((m) => m.direction === 'Inbound').map((m) => m.text));
    return this.script()?.find((c) => c.name === this.customer())?.lines.filter((l) => !said.has(l.text)) ?? [];
  });

  // The text and its state belong to one conversation.
  private readonly draft = linkedSignal({ source: this.inbox.selectedId, computation: () => ({ text: '' }) });
  protected readonly messageForm = form(this.draft, (path) => maxLength(path.text, 500));
  protected readonly state = linkedSignal<string | undefined, 'idle' | 'busy' | 'tooMany' | 'failed'>({
    source: this.inbox.selectedId,
    computation: () => 'idle',
  });

  protected submit(event: Event): void {
    event.preventDefault();
    const text = this.draft().text.trim();
    if (text && this.messageForm().valid()) this.send({ text }, () => this.draft.set({ text: '' }));
  }

  protected say(line: Line): void {
    this.send(line.isReceipt ? { sendReceipt: true } : { text: line.text });
  }

  private send(message: { text: string } | { sendReceipt: true }, sent?: () => void): void {
    const id = this.inbox.selectedId();
    if (!id || this.state() === 'busy') return;
    const finish = (state: 'idle' | 'tooMany' | 'failed') => {
      if (this.inbox.selectedId() !== id) return;
      this.state.set(state);
      if (state === 'idle') sent?.();
    };
    this.state.set('busy');
    this.http.post(`/api/demo/conversations/${id}/messages`, { id: crypto.randomUUID(), ...message }).subscribe({
      next: () => finish('idle'),
      error: (e: HttpErrorResponse) => finish(e.status === 429 ? 'tooMany' : 'failed'),
    });
  }
}
