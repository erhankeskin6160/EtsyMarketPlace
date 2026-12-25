import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { TranslocoDirective } from '@jsverse/transloco';
import {
  CarrierAccountSession,
  CarrierQuote,
  OrderFulfillmentItem
} from '../../../core/models/orders.models';

export interface OrdersCarrierQuotesPaneVm {
  activeWorkspaceTab: 'carriers' | 'details';
  selectedOrder: OrderFulfillmentItem | null;
  carrierQuotes: CarrierQuote[];
  readonly filteredQuotes: CarrierQuote[];
  readonly liveQuotesCount: number;
  readonly estimatedQuotesCount: number;
  quoteDisplayMode: 'freight_only' | 'all_in_ddp';
  showAllQuoteDetails: boolean;
  selectedCarrierFilter: string;
  isCapturingBrowserToken: boolean;
  readonly carrierWarningMessage: string | null;
  quotesErrorMessage: string | null;
  carrierSessions: CarrierAccountSession[];
  isLoadingQuotes: boolean;
  readonly skeletonQuoteCards: number[];
  readonly isDdpEnabled: boolean;
  customsQuantity: number;
  customsDeclaredValueUsd: number;
  isBarcodeExpanded: boolean;
  readonly selectedCarrierQuote: CarrierQuote | null;
  setQuoteDisplayMode(mode: 'freight_only' | 'all_in_ddp'): void;
  toggleAllQuoteDetails(): void;
  triggerNavlungoBrowserCapture(interactive?: boolean): void;
  openSessionModal(carrier: CarrierAccountSession): void;
  dismissCarrierWarning(event?: Event): void;
  loadQuotesForSelected(): void;
  getBrokerLogoUrl(carrierKeyOrName?: string): string;
  getShippingCarrierLogoUrl(quote: { serviceType?: string; serviceCode?: string; carrierKey?: string; carrierName?: string; logoUrl?: string } | null | undefined): string;
  onQuoteLogoError(event: Event, carrierKey?: string): void;
  getQuoteCountForTab(tab: string): number;
  isQuoteExpanded(quote: CarrierQuote): boolean;
  onQuoteCardClick(quote: CarrierQuote, event?: Event): void;
  getDisplayPriceUsd(quote: CarrierQuote): number;
  getDisplayPriceTry(quote: CarrierQuote): number;
  hasCustomsBreakdown(quote: CarrierQuote): boolean;
  applyCarrierQuote(quote: CarrierQuote, withDdp?: boolean): void;
  toggleQuoteDetails(quote: CarrierQuote, event?: Event): void;
  toggleDdpMode(enabled?: boolean, event?: Event): void;
  getActiveHsCode(): string;
}

@Component({
  selector: 'app-orders-carrier-quotes-pane',
  standalone: true,
  imports: [CommonModule, TranslocoDirective],
  templateUrl: './orders-carrier-quotes-pane.component.html',
  styleUrls: ['./orders-carrier-quotes-pane.component.css']
})
export class OrdersCarrierQuotesPaneComponent {
  @Input({ required: true }) vm!: OrdersCarrierQuotesPaneVm;
}
