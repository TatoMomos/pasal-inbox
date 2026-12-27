export type ChannelKind = 'Simulator' | 'Telegram' | 'WhatsApp' | 'Messenger' | 'Instagram';

export interface Conversation {
  id: string;
  channel: ChannelKind;
  customerName: string;
  lastMessagePreview: string;
  lastMessageAt: string;
  unreadCount: number;
}

export interface Message {
  id: string;
  direction: 'Inbound' | 'Outbound';
  text: string;
  sentAt: string;
  status: 'Received' | 'Queued' | 'Sending' | 'Sent' | 'Failed';
  error: string | null;
}
