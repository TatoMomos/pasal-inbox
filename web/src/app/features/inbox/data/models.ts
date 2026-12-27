export type ChannelKind = 'Simulator' | 'Telegram' | 'WhatsApp' | 'Messenger' | 'Instagram';

export interface Conversation {
  id: string;
  channel: ChannelKind;
  customerName: string;
  lastMessagePreview: string;
  lastMessageAt: string;
  unreadCount: number;
  category: MessageCategory | null;
  categoryConfidence: 'Low' | 'Medium' | 'High' | null;
  isUrgent: boolean;
}

export type MessageCategory = 'Other' | 'Order' | 'PriceQuestion' | 'DeliveryQuestion' | 'Complaint' | 'Spam';

export interface Suggestion {
  id: string;
  answersMessageId: string;
  text: string;
  sources: string[];
  needsCheck: boolean;
  status: 'Proposed' | 'Sent' | 'Discarded';
}

/** The AI suggestion for the customer's latest message. */
export type SuggestionState =
  | { kind: 'loading' }
  | { kind: 'failed' }
  | { kind: 'none' }
  | { kind: 'ready'; suggestion: Suggestion };

export interface Message {
  id: string;
  direction: 'Inbound' | 'Outbound';
  text: string;
  sentAt: string;
  status: 'Received' | 'Queued' | 'Sending' | 'Sent' | 'Failed';
  error: string | null;
}
