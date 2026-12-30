import { ApplicationRef, signal } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Session } from '../../../core/session';
import { isReplyWindowOver } from '../data/channel-rules';
import { InboxLive, LiveHandlers, LiveState } from '../data/inbox-live';
import { Conversation, Message, Order, Payment, Sales, Suggestion } from '../data/models';
import { InboxPage } from './inbox-page';

const conversation = (over: Partial<Conversation> = {}): Conversation => ({
  id: 'c1', channel: 'Telegram', customerName: 'Sita Rai', lastMessagePreview: 'XL cha?',
  lastMessageAt: '2026-12-27T10:00:00Z', unreadCount: 0, category: null, categoryConfidence: null, isUrgent: false, ...over,
});
const message = (over: Partial<Message> = {}): Message => ({
  id: 'm1', direction: 'Inbound', text: 'XL cha?', sentAt: '2026-12-27T10:00:00Z', status: 'Received', error: null, ...over,
});

const suggestion = (over: Partial<Suggestion> = {}): Suggestion => ({
  id: 's1', answersMessageId: 'm1', text: 'Cha hajur, Rs 1500', sources: ['Cotton Kurta'], needsCheck: false,
  status: 'Proposed', ...over,
});
const order = (over: Partial<Order> = {}): Order => ({
  id: 'o1', status: 'Draft', customerName: 'Sita', phone: '9800000000', address: 'Patan', deliveryFee: 100, total: 1600,
  lines: [{ productId: 1, productName: 'Cotton Kurta', unitPrice: 1500, quantity: 1, options: 'L', inStock: true }],
  isCashOnDelivery: false, isPaid: false, notes: '', missing: [], version: 'v1', ...over,
});
const payment = (over: Partial<Payment> = {}): Payment => ({
  id: 'p1', attachmentId: 'a1', wallet: 'Esewa', amountNpr: 1600, transactionId: 'TX1', paidAt: null, outcome: 'Completed',
  status: 'Unverified', orderId: 'o1', issues: [], ...over,
});
const SALES_URL = '/api/conversations/c1/sales';
const SUGGESTION_URL = '/api/conversations/c1/suggestion';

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

  async function open(conversations: Conversation[], id?: string, messages: Message[] = [message()], aiEnabled = false,
    sales: Sales = { orders: [], payments: [] }) {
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
    http.expectOne('/api/info').flush({ aiEnabled });
    http.expectOne('/api/conversations').flush(conversations);
    if (id) http.expectOne(`/api/conversations/${id}/messages`).flush(messages);
    if (id) http.expectOne(`/api/conversations/${id}/sales`).flush(sales);
    if (sales.orders.some((o) => o.status === 'Draft')) {
      // The page isn't stable until this request, which starts once the sales have loaded, is answered.
      await new Promise((resolve) => setTimeout(resolve));
      TestBed.tick();
      http.expectOne('/api/products').flush([
        { id: 1, name: 'Cotton Kurta', details: '', priceNpr: 1500, stock: 5 },
        { id: 2, name: 'Dhaka Topi', details: '', priceNpr: 650, stock: 5 },
      ]);
    }
    await settle();
  }

  const type = async (text: string) => {
    const box = el.querySelector('textarea')!;
    box.value = text;
    box.dispatchEvent(new Event('input'));
    await settle();
  };
  const sendButton = () => el.querySelector<HTMLButtonElement>('pasal-conversation-thread form button')!;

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
    http.expectOne('/api/info').flush('down', down);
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
    http.expectOne(SALES_URL).flush({ orders: [], payments: [] });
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

  it('stops a reply that is too long for the channel', async () => {
    await open([conversation({ channel: 'Instagram' })], 'c1');

    await type('क'.repeat(400));
    expect(el.textContent).toContain('about 20% too long for Instagram');
    expect(sendButton().disabled).toBe(true);

    await type('क'.repeat(333));
    expect(el.textContent).not.toContain('too long');
    expect(sendButton().disabled).toBe(false);
  });

  it('warns when the 24-hour reply window is over, but only on channels that have one', async () => {
    const hoursAgo = (h: number) => new Date(Date.now() - h * 3_600_000).toISOString();
    const thread = [message({ sentAt: hoursAgo(25) }), message({ id: 'm2', direction: 'Outbound', status: 'Sent', sentAt: hoursAgo(1) })];
    expect(isReplyWindowOver('Telegram', thread, Date.now())).toBe(false);
    expect(isReplyWindowOver('WhatsApp', [message({ sentAt: hoursAgo(23) })], Date.now())).toBe(false);

    await open([conversation({ channel: 'WhatsApp' })], 'c1', thread);
    expect(el.textContent).toContain('WhatsApp will probably refuse a reply');
    await type('Cha');
    expect(sendButton().disabled).toBe(false);
  });

  it('shows why a reply was not delivered', async () => {
    await open([conversation()], 'c1', [message({ direction: 'Outbound', status: 'Failed', error: 'bot was blocked' })]);

    expect(el.querySelector('.message .failed')?.textContent).toContain('bot was blocked');
  });

  it('shows what the AI thinks a conversation is about', async () => {
    await open([conversation({ category: 'DeliveryQuestion', categoryConfidence: 'Low', isUrgent: true })]);

    const labels = [...el.querySelectorAll('.label')].map((l) => l.textContent);
    expect(labels).toEqual(['Delivery?', 'Urgent']);
  });

  it('does not ask for suggestions when AI is off', async () => {
    await open([conversation()], 'c1');

    http.expectNone(SUGGESTION_URL);
    expect(el.querySelector('pasal-suggestion-panel')).toBeNull();
  });

  const panelButton = (text: string) =>
    [...el.querySelectorAll<HTMLButtonElement>('pasal-suggestion-panel button')].find((b) => b.textContent?.includes(text))!;

  it('puts a suggestion in the box and only sends it when the agent does', async () => {
    await open([conversation()], 'c1', [message()], true);
    await flush(SUGGESTION_URL, suggestion({ needsCheck: true }));
    const panel = el.querySelector('pasal-suggestion-panel')!;
    expect(panel.textContent).toContain('Written by AI');
    expect(panel.textContent).toContain('Based on: Cotton Kurta');
    expect(panel.textContent).toContain('Check this before sending');

    panelButton('Use this reply').click();
    await settle();
    http.expectNone('/api/conversations/c1/messages');
    expect(el.querySelector('textarea')!.value).toBe('Cha hajur, Rs 1500');

    await type('Cha hajur, Rs 1500. Kun size?');
    sendButton().click();
    const request = http.expectOne('/api/conversations/c1/messages');
    expect(request.request.body).toMatchObject({ text: 'Cha hajur, Rs 1500. Kun size?', suggestionId: 's1' });
    request.flush('taken', { status: 409, statusText: 'Conflict' });
    await settle();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Someone already sent this suggestion');
  });

  it('lets the agent discard a suggestion and ask for another', async () => {
    await open([conversation()], 'c1', [message()], true);
    await flush(SUGGESTION_URL, suggestion());

    panelButton('Discard').click();
    http.expectOne(`${SUGGESTION_URL}/s1/discard`).flush(null);
    await settle();
    panelButton('Suggest a reply').click();
    const again = http.expectOne(SUGGESTION_URL);
    expect(again.request.body).toEqual({ again: true });
    again.flush(suggestion({ id: 's2', text: 'Arko reply' }));
    await settle();
    expect(el.querySelector('pasal-suggestion-panel')?.textContent).toContain('Arko reply');
  });

  it('offers a retry when the AI fails, without blocking a manual reply', async () => {
    await open([conversation()], 'c1', [message()], true);
    http.expectOne(SUGGESTION_URL).flush('down', { status: 503, statusText: 'Unavailable' });
    await settle();

    expect(panelButton('Try again')).toBeTruthy();
    await type('Cha');
    expect(sendButton().disabled).toBe(false);
  });

  it('suggests nothing when the shop had the last word', async () => {
    await open([conversation()], 'c1', [message({ direction: 'Outbound', status: 'Sent' })], true);

    http.expectNone(SUGGESTION_URL);
    expect(el.querySelector('pasal-suggestion-panel')).toBeNull();
  });

  const salesButton = (text: string) =>
    [...el.querySelectorAll<HTMLButtonElement>('pasal-sales-panel button')].find((b) => b.textContent?.includes(text))!;
  const fill = async (label: string, value: string) => {
    const field = [...el.querySelectorAll('pasal-order-editor label')].find((l) => l.textContent?.includes(label))!;
    const box = field.querySelector('input')!;
    box.value = value;
    box.dispatchEvent(new Event('input'));
    await settle();
  };
  const openWithSales = (sales: Partial<Sales>, aiEnabled = false) =>
    open([conversation()], 'c1', [message({ direction: 'Outbound', status: 'Sent' })], aiEnabled, { orders: [], payments: [], ...sales });

  it('shows a customer image once it is stored', async () => {
    await open([conversation()], 'c1', [message({ image: { id: 'a1', state: 'Stored' } }),
      message({ id: 'm2', image: { id: 'a2', state: 'Failed' } })]);

    expect([...el.querySelectorAll('.message img')].map((i) => i.getAttribute('src'))).toEqual(['/api/images/a1']);
    expect(el.textContent).toContain("couldn't be downloaded");
  });

  it('creates an order from the chat, or an empty one when AI is off', async () => {
    await openWithSales({}, true);
    salesButton('Create order from chat').click();
    const request = http.expectOne('/api/conversations/c1/orders/draft');
    expect(request.request.body).toEqual({ useAi: true });
    request.flush('down', { status: 503, statusText: 'Unavailable' });
    await flush(SALES_URL, { orders: [], payments: [] });
    expect(el.querySelector('pasal-sales-panel [role="alert"]')?.textContent).toContain('fill it in by hand');
  });

  it('hides AI order reading when AI is off', async () => {
    await openWithSales({});
    expect(salesButton('Create order from chat')).toBeUndefined();
    expect(salesButton('Start an empty order')).toBeTruthy();
  });

  it('saves edits with the version the agent saw, and only then allows confirming', async () => {
    await openWithSales({ orders: [order()] });
    expect(salesButton('Confirm, wait').disabled).toBe(false);

    await fill('Quantity', '2');
    expect(salesButton('Confirm, wait').disabled).toBe(true);
    salesButton('Save changes').click();
    const save = http.expectOne('/api/orders/o1');
    expect(save.request.body).toEqual({
      version: 'v1', customerName: 'Sita', phone: '9800000000', address: 'Patan', deliveryFee: 100,
      lines: [{ productId: 1, quantity: 2, options: 'L' }],
    });
    save.flush(null);
    await flush(SALES_URL, { orders: [order({ version: 'v2', total: 3100, lines: [{ ...order().lines[0], quantity: 2 }] })], payments: [] });
    expect(el.textContent).toContain('Total: Rs 3,100');
    expect(salesButton('Confirm, wait').disabled).toBe(false);
  });

  it('does not lose what the agent is typing when a live update arrives', async () => {
    await openWithSales({ orders: [order()] });
    await fill('Address', 'Pokhara');

    live.changed('c1');
    fixture.detectChanges();
    http.expectOne('/api/conversations').flush([conversation()]);
    http.expectOne('/api/conversations/c1/messages').flush([message({ direction: 'Outbound', status: 'Sent' })]);
    http.expectOne(SALES_URL).flush({ orders: [order()], payments: [] });
    await settle();

    const address = [...el.querySelectorAll('pasal-order-editor label')].find((l) => l.textContent?.includes('Address'))!;
    expect(address.querySelector('input')!.value).toBe('Pokhara');
  });

  it('rejects invalid quantities and lists what is missing', async () => {
    await openWithSales({ orders: [order({ missing: ['Phone', 'Address'] })] });
    expect(el.textContent).toContain('Still needed: phone number, address');
    expect(salesButton('Confirm, cash').disabled).toBe(true);

    for (const bad of ['0', '1.5', '']) {
      await fill('Quantity', bad);
      expect(salesButton('Save changes').disabled).toBe(true);
    }
  });

  it('warns about a doubtful payment and sends the issues the agent accepted', async () => {
    await openWithSales({
      orders: [order({ status: 'AwaitingPayment' })],
      payments: [payment({ amountNpr: 160, issues: ['AmountMismatch', 'DuplicateTransaction'] })],
    });
    const card = el.querySelector('pasal-payment-card')!;
    expect(card.textContent).toContain("doesn't match the order total of Rs 1,600");
    expect(card.textContent).toContain('already on another screenshot');

    salesButton('Mark order paid anyway').click();
    const verify = http.expectOne('/api/payments/p1/verify');
    expect(verify.request.body).toEqual({ orderId: 'o1', acceptedIssues: ['AmountMismatch', 'DuplicateTransaction'] });
    verify.flush(null);
    await flush(SALES_URL, { orders: [order({ status: 'ToDispatch', isPaid: true })], payments: [payment({ status: 'Verified' })] });
    expect(el.textContent).toContain('Accepted');
    expect(salesButton('Mark as dispatched')).toBeTruthy();
  });

  it('cannot accept a payment without a confirmed order', async () => {
    await openWithSales({ payments: [payment({ orderId: null, issues: ['NoOrder'] })] });
    expect(el.textContent).toContain('Confirm the order first');
    expect(salesButton('paid')).toBeUndefined();
  });

  it('disconnects live updates when the page closes', async () => {
    await open([]);
    fixture.destroy();
    expect(disconnected).toBe(true);
  });

  it('names saved demo replies and missing AI answers for what they are', async () => {
    await open([conversation()], 'c1', [message()], true);
    await flush(SUGGESTION_URL, suggestion({ isSaved: true }));
    expect(el.querySelector('pasal-suggestion-panel')!.textContent).toContain('saved for the demo');

    fixture.componentInstance['store'].suggest(true);
    http.expectOne(SUGGESTION_URL).flush(null, { status: 429, statusText: 'Too Many Requests' });
    await settle();
    expect(el.querySelector('pasal-suggestion-panel')!.textContent).toContain('no AI answer for this message');
    expect(el.querySelector('pasal-customer-simulator')).toBeNull();
  });

  it.each([
    [true, 'Your own messages go to real AI'],
    [false, 'Only the suggested messages get AI answers here'],
  ])('lets a demo visitor write as the customer (real AI: %s)', async (realAi, note) => {
    await open([conversation({ channel: 'Simulator' })], 'c1');
    const loading = TestBed.inject(Session).load();
    http.expectOne('/api/session').flush({ email: 'Demo visitor', isOwner: false, isDemo: true });
    await loading;
    fixture.detectChanges();
    http.expectOne('/api/demo').flush({ enabled: true, realAi });
    await flush('/api/demo/script', [
      { name: 'Sita Rai', lines: [{ text: 'XL cha?', isReceipt: false }, { text: 'Dinu na', isReceipt: false }, { text: '[photo]', isReceipt: true }] },
    ]);
    const panel = el.querySelector('pasal-customer-simulator')!;
    expect(panel.textContent).toContain(note);
    const suggested = [...panel.querySelectorAll<HTMLButtonElement>('li button')];
    expect(suggested.map((b) => b.textContent!.trim())).toEqual(['Dinu na', 'Send a payment screenshot (a made-up one)']);

    const url = '/api/demo/conversations/c1/messages';
    suggested[1].click();
    const receipt = http.expectOne(url);
    expect(receipt.request.body).toMatchObject({ sendReceipt: true });
    receipt.flush(null);
    await settle();

    const box = panel.querySelector('input')!;
    box.value = 'Red cha?';
    box.dispatchEvent(new Event('input'));
    panel.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    const own = http.expectOne(url);
    expect(own.request.body).toMatchObject({ text: 'Red cha?' });
    own.flush(null, { status: 429, statusText: 'Too Many Requests' });
    await settle();
    expect(panel.querySelector('[role="alert"]')!.textContent).toContain('suggested ones still work');
    expect(box.value).toBe('Red cha?');
  });
});
