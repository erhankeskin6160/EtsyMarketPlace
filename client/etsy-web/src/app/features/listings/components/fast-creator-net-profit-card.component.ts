import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TranslocoDirective } from '@jsverse/transloco';
import {
  EtsyNetProfitBreakdown,
  VariationNetProfitRow,
  VariationNetProfitSummary
} from '../../../core/utils/etsy-fee-calculator';

export interface FastCreatorNetProfitVm {
  netProfitBreakdown: EtsyNetProfitBreakdown | null;
  includeOffsiteAdsFee: boolean;
  estimatedShippingCostUsd: number | null;
  usdTryRate: number;
  hasActiveVariations: boolean;
  selectedProfitVariationKey: string;
  minVariationPrice: number;
  maxVariationPrice: number;
  variationProfitRows: VariationNetProfitRow[];
  variationProfitSummary: VariationNetProfitSummary;
  isRunningPricingAgent: boolean;
  saveDraftToStorage(): void;
  openShippingDrawer(): void;
  runAiPricingAgent(): void;
  selectProfitVariation(key: string): void;
}

@Component({
  selector: 'app-fast-creator-net-profit-card',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  templateUrl: './fast-creator-net-profit-card.component.html',
  styleUrls: ['./fast-creator-net-profit-card.component.css']
})
export class FastCreatorNetProfitCardComponent {
  @Input({ required: true }) vm!: FastCreatorNetProfitVm;
}
