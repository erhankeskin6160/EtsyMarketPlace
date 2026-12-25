import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TranslocoDirective } from '@jsverse/transloco';
import { CountrySelectComponent } from '../../../core/components/country-select.component';
import { WorldCountry } from '../../../core/data/world-countries.data';
import { CarrierQuote, OrderFulfillmentItem } from '../../../core/models/orders.models';

export interface OrdersAddressAndLabelModalsVm {
  isLabelPreviewOpen: boolean;
  readonly selectedCarrierQuote: CarrierQuote | null;
  selectedOrder: OrderFulfillmentItem | null;
  isAddressModalOpen: boolean;
  rawAddressInput: string;
  isAiParsing: boolean;
  aiParseSuccessMessage: string | null;
  aiParseErrorMessage: string | null;
  editAddressModel: {
    buyerName: string;
    buyerEmail: string;
    phone: string;
    streetAddress: string;
    secondAddress: string;
    city: string;
    state: string;
    postalCode: string;
    country: string;
    countryCode: string;
    iossNumber: string;
  };
  closeLabelPreviewModal(): void;
  printLabel(): void;
  closeAddressModal(): void;
  formatOrderNumber(orderNumber?: string | null): string;
  parseAddressWithAi(): void;
  pasteFromClipboard(): void;
  fillRawAddressFromSelectedOrder(): void;
  clearRawAddressInput(): void;
  setEtsyIoss(code: string): void;
  onAddressCountrySelected(country: WorldCountry): void;
  onAddressCountryCodeManualChange(code: string): void;
  saveEditedAddress(): void;
}

@Component({
  selector: 'app-orders-address-and-label-modals',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective, CountrySelectComponent],
  templateUrl: './orders-address-and-label-modals.component.html',
  styleUrls: ['./orders-address-and-label-modals.component.css']
})
export class OrdersAddressAndLabelModalsComponent {
  @Input({ required: true }) vm!: OrdersAddressAndLabelModalsVm;
}
