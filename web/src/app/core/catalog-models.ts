export interface Product {
  id: number;
  name: string;
  details: string;
  priceNpr: number;
  stock: number;
  /** Sent back with every change, so two people can't overwrite each other. */
  version: string;
}

export interface FaqEntry {
  id: number;
  question: string;
  answer: string;
  version: string;
}
