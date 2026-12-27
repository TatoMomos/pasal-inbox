import { ChannelKind, Message } from './models';

const DAY_MS = 24 * 60 * 60 * 1000;

/** How many percent a reply is over the channel's limit. The server checks the same limits (ReplyLimit.cs). */
export function percentTooLong(channel: ChannelKind, text: string): number {
  let ratio: number;
  switch (channel) {
    case 'Instagram':
      // Instagram counts bytes, and a Nepali letter takes three.
      ratio = new TextEncoder().encode(text).length / 1000;
      break;
    case 'Messenger':
      ratio = text.length / 2000;
      break;
    default:
      ratio = text.length / 4096;
  }
  return ratio > 1 ? Math.ceil((ratio - 1) * 100) : 0;
}

/** Meta's channels normally only accept a reply within 24 hours of the customer's last message. */
export function isReplyWindowOver(channel: ChannelKind, messages: Message[], now: number): boolean {
  if (channel !== 'WhatsApp' && channel !== 'Messenger' && channel !== 'Instagram') return false;
  const last = messages.filter((m) => m.direction === 'Inbound').at(-1);
  return !!last && now - Date.parse(last.sentAt) > DAY_MS;
}
