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
  /** Can be shown once it is stored. */
  image?: { id: string; state: 'Pending' | 'Stored' | 'Failed' } | null;
}

export type OrderStatus = 'Draft' | 'AwaitingPayment' | 'ToDispatch' | 'Dispatched' | 'Cancelled';
export type OrderAction = 'Confirm' | 'ConfirmCashOnDelivery' | 'Dispatch' | 'Cancel';
export type OrderDetail = 'Items' | 'CustomerName' | 'Phone' | 'Address';

export interface OrderLine {
  productId: number;
  productName: string;
  unitPrice: number;
  quantity: number;
  options: string;
  inStock: boolean;
}

export interface Order {
  id: string;
  status: OrderStatus;
  lines: OrderLine[];
  customerName: string;
  phone: string;
  address: string;
  deliveryFee: number;
  total: number;
  isCashOnDelivery: boolean;
  isPaid: boolean;
  notes: string;
  missing: OrderDetail[];
  /** Sent back with every change, so agents can't overwrite each other. */
  version: string;
}

export interface OrderEdit {
  version: string;
  lines: { productId: number; quantity: number; options: string }[];
  customerName: string;
  phone: string;
  address: string;
  deliveryFee: number;
}

export type PaymentIssue =
  | 'NoOrder'
  | 'AmountMissing'
  | 'AmountMismatch'
  | 'TransactionIdMissing'
  | 'DuplicateTransaction'
  | 'NotCompleted'
  | 'HardToRead';

export interface Payment {
  id: string;
  attachmentId: string;
  wallet: 'Other' | 'Esewa' | 'Khalti' | 'Bank';
  amountNpr: number | null;
  transactionId: string | null;
  paidAt: string | null;
  outcome: 'Unclear' | 'Completed' | 'Pending' | 'Failed';
  status: 'Unverified' | 'Verified' | 'Rejected';
  orderId: string | null;
  issues: PaymentIssue[];
}

export interface Sales {
  orders: Order[];
  payments: Payment[];
}

export interface Product {
  id: number;
  name: string;
  details: string;
  priceNpr: number;
  stock: number;
}
