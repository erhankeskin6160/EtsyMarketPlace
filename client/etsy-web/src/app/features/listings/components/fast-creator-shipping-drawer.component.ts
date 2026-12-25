import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TranslocoDirective } from '@jsverse/transloco';
import {
  AgentCarrierQuoteSummaryDto,
  VariationPricingAgentResultDto
} from '../../../core/services/etsy-api.service';

export interface FastCreatorShippingDrawerVm {
  isShippingDrawerOpen: boolean;
  estimatedShippingCostUsd: number | null;
  agentTargetCountry: string;
  agentBaseWeightGrams: number;
  agentLengthCm: number;
  agentWidthCm: number;
  agentHeightCm: number;
  readonly computedDesi: number;
  agentProductionCostUsd: number;
  usdTryRate: number;
  agentTargetMarginPct: number;
  isLoadingCarrierQuotes: boolean;
  carrierQuotesError: string;
  drawerCarrierQuotes: AgentCarrierQuoteSummaryDto[];
  selectedCarrierKey: string;
  readonly hasPricingVariations: boolean;
  variationRows: Array<{ key: string }>;
  isRunningPricingAgent: boolean;
  pricingAgentError: string;
  pricingAgentResult: VariationPricingAgentResultDto | null;
  isCompetitorPanelOpen: boolean;
  readonly scannedCompetitorsCount: number;
  toggleShippingDrawer(): void;
  closeShippingDrawer(): void;
  fetchDrawerCarrierQuotes(): void;
  applyCarrierQuoteToListing(quote: AgentCarrierQuoteSummaryDto): void;
  getCarrierLogo(carrierKey: string): string;
  runAiPricingAgent(): void;
  toggleCompetitorPanel(): void;
  openCompetitorPanel(): void;
}

@Component({
  selector: 'app-fast-creator-shipping-drawer',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  templateUrl: './fast-creator-shipping-drawer.component.html',
  styleUrls: ['./fast-creator-shipping-drawer.component.css']
})
export class FastCreatorShippingDrawerComponent {
  @Input({ required: true }) vm!: FastCreatorShippingDrawerVm;
}
