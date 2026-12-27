import { ApplicationRef, signal } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { InboxLive, LiveHandlers, LiveState } from '../data/inbox-live';
import { Conversation, Message } from '../data/models';
import { InboxPage } from './inbox-page';

const conversation = (over: Partial<Conversation> = {}): Conversation => ({
  id: 'c1', channel: 'Telegram', customerName: 'Sita Rai', lastMessagePreview: 'XL cha?',
  lastMessageAt: '2026-12-27T10:00:00Z', unreadCount: 0, ...over,
});
const message = (over: Partial<Message> = {}): Message => ({
  id: 'm1', direction: 'Inbound', text: 'XL cha?', sentAt: '2026-12-27T10:00:00Z', status: 'Received', error: null, ...over,
});

describe('InboxPage', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<InboxPage>;
  let el: HTMLElement;
  let live: LiveHandlers;
  let disconnected: boolean;
  let liveState: ReturnType<typeof signal<LiveState>>;

  const settle = () => TestBed.inject(ApplicationRef).whenStable();
  const flush = async (url: string, body: unknown) => {
    fixture.detectChanges();
    http.expectOne(url).flush(body as object);
    await settle();
  };

  async function open(conversations: Conversation[], id?: string, messages: Message[] = [message()]) {
    disconnected = false;
    liveState = signal<LiveState>('live');
    const fakeLive = {
      state: liveState,
      connect: (handlers: LiveHandlers) => {
        live = handlers;
        return () => (disconnected = true);
      },
    };
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: InboxLive, useValue: fakeLive },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(InboxPage);
    el = fixture.nativeElement;
    if (id) fixture.componentRef.setInput('conversationId', id);
    fixture.detectChanges();
    http.expectOne('/health').flush('Healthy');
    http.expectOne('/api/conversations').flush(conversations);
    if (id) http.expectOne(`/api/conversations/${id}/messages`).flush(messages);
    await settle();
  }

  const type = async (text: string) => {
    const box = el.querySelector('textarea')!;
    box.value = text;
    box.dispatchEvent(new Event('input'));
    await settle();
  };
  const sendButton = () => el.querySelector<HTMLButtonElement>('form button')!;

  afterEach(() => http.verify());

  it('shows the empty state and a connected API', async () => {
    await open([]);

    expect(el.textContent).toContain('No conversations yet');
    expect(el.querySelector('[role="status"]')?.textContent).toContain('connected');
  });

  it('tells the user when the API is down', async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: InboxLive, useValue: { state: signal('offline'), connect: () => () => undefined } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(InboxPage);
    el = fixture.nativeElement;
    fixture.detectChanges();
    const down = { status: 503, statusText: 'Service Unavailable' };
    http.expectOne('/health').flush('down', down);
    http.expectOne('/api/conversations').flush('down', down);
    await settle();

    expect(el.querySelector('[role="status"]')?.textContent).toContain('docker compose up');
    expect(el.querySelector('[role="status"]')?.textContent).toContain('Live updates paused');
    expect(el.querySelector('[role="alert"]')?.textContent).toContain("Couldn't load conversations");
  });

  it('lists conversations with unread counts', async () => {
    await open([conversation({ unreadCount: 2 })]);

    const link = el.querySelector('pasal-conversation-list a')!;
    expect(link.getAttribute('href')).toBe('/inbox/c1');
    expect(link.textContent).toContain('Sita Rai');
    expect(link.querySelector('.badge')?.textContent).toContain('2 unread');
  });

  it('marks an unread conversation as read when it is opened', async () => {
    await open([conversation({ unreadCount: 1 })], 'c1');

    http.expectOne('/api/conversations/c1/read').flush(null);
    expect(el.querySelector('.message p')?.textContent).toBe('XL cha?');
  });

  it('shows new messages when the server says the conversation changed', async () => {
    await open([conversation()], 'c1');

    live.changed('c1');
    await Promise.resolve();
    fixture.detectChanges();
    http.expectOne('/api/conversations').flush([conversation()]);
    http.expectOne('/api/conversations/c1/messages').flush([message(), message({ id: 'm2', text: 'Kati ho?' })]);
    await settle();

    expect([...el.querySelectorAll('.message p')].map((p) => p.textContent)).toEqual(['XL cha?', 'Kati ho?']);
  });

  it('refreshes again when a change arrives while a refresh is running', async () => {
    await open([conversation()]);

    live.changed('other');
    fixture.detectChanges();
    const running = http.expectOne('/api/conversations');
    live.changed('other');
    running.flush([conversation()]);
    await new Promise((resolve) => setTimeout(resolve));

    await flush('/api/conversations', [conversation({ customerName: 'Newest' })]);
    expect(el.textContent).toContain('Newest');
  });

  it('sends a reply and clears the box', async () => {
    await open([conversation()], 'c1');
    expect(sendButton().disabled).toBe(true);

    await type('  Cha, Rs 1500 ');
    sendButton().click();
    const request = http.expectOne('/api/conversations/c1/messages');
    expect(request.request.body.text).toBe('Cha, Rs 1500');
    request.flush(message({ id: 'm2', direction: 'Outbound', status: 'Queued' }));
    await settle();

    expect(el.querySelector('textarea')!.value).toBe('');
  });

  it('keeps the text after a failure and retries with the same message id', async () => {
    await open([conversation()], 'c1');
    await type('Cha');

    sendButton().click();
    const first = http.expectOne('/api/conversations/c1/messages');
    first.flush('error', { status: 500, statusText: 'Error' });
    await settle();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain("Couldn't send");
    expect(el.querySelector('textarea')!.value).toBe('Cha');

    sendButton().click();
    const retry = http.expectOne('/api/conversations/c1/messages');
    expect(retry.request.body.id).toBe(first.request.body.id);
    retry.flush(message({ id: 'm2', direction: 'Outbound', status: 'Queued' }));
    await settle();
  });

  it('shows why a reply was not delivered', async () => {
    await open([conversation()], 'c1', [message({ direction: 'Outbound', status: 'Failed', error: 'bot was blocked' })]);

    expect(el.querySelector('.message .failed')?.textContent).toContain('bot was blocked');
  });

  it('disconnects live updates when the page closes', async () => {
    await open([]);
    fixture.destroy();
    expect(disconnected).toBe(true);
  });
});
