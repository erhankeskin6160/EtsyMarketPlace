import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TranslocoDirective } from '@jsverse/transloco';

export interface FastCreatorLogisticsModalsVm {
  // Return Policy Modal
  isReturnPolicyModalOpen: boolean;
  isCreatingReturnPolicy: boolean;
  newPolicyAcceptsReturns: boolean;
  newPolicyAcceptsExchanges: boolean;
  newPolicyDeadline: number | null;
  readonly returnPolicyDeadlineOptions: number[];
  readonly newPolicyPreviewTitle: string;
  returnPolicyModalError: string;
  closeReturnPolicyModal(): void;
  submitCreateReturnPolicy(): void;

  // Shipping Profile Modal
  isShippingProfileModalOpen: boolean;
  isCreatingShippingProfile: boolean;
  newSpMinDeliveryDays: number;
  newSpMaxDeliveryDays: number;
  newSpFreeShipping: boolean;
  newSpPrimaryCost: number;
  newSpSecondaryCost: number;
  newSpOriginCountry: string;
  readonly shippingOriginOptions: string[];
  newSpDestinationKey: string;
  newSpOriginPostalCode: string;
  newSpTitle: string;
  readonly newSpPreviewLabel: string;
  shippingProfileModalError: string;
  closeShippingProfileModal(): void;
  onNewSpMinDeliveryDaysChange(): void;
  onNewSpFreeShippingChange(): void;
  submitCreateShippingProfile(): void;

  // Readiness State Modal
  isReadinessStateModalOpen: boolean;
  isCreatingReadinessState: boolean;
  newRsType: 'made_to_order' | 'ready_to_ship';
  newRsMinTime: number;
  newRsMaxTime: number;
  readonly readinessDurationOptions: number[];
  newRsUnit: 'days' | 'weeks';
  readonly newRsPreviewLabel: string;
  readinessStateModalError: string;
  closeReadinessStateModal(): void;
  onNewRsMinChange(): void;
  submitCreateReadinessState(): void;

  // Scope error recovery
  isEtsyScopeError(errorText: string | null | undefined): boolean;
  openEtsyApiSettings(): void;
}

@Component({
  selector: 'app-fast-creator-logistics-modals',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  templateUrl: './fast-creator-logistics-modals.component.html',
  styleUrls: ['./fast-creator-logistics-modals.component.css']
})
export class FastCreatorLogisticsModalsComponent {
  @Input({ required: true }) vm!: FastCreatorLogisticsModalsVm;
}
