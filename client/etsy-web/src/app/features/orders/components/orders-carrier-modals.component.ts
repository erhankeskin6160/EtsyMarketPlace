import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { SafeUrl } from '@angular/platform-browser';
import { TranslocoDirective } from '@jsverse/transloco';
import { CarrierAccountSession } from '../../../core/models/orders.models';
import {
  NavlungoShippingConfigViewDto,
  NavlungoShippingSenderAddressDto,
  NavlungoStoreItemDto,
  NavlungoStoreStatusDto
} from '../../../core/services/etsy-api.service';

export interface OrdersCarrierModalsVm {
  readonly isAdmin: () => boolean;
  isSessionModalOpen: boolean;
  activeModalCarrier: CarrierAccountSession | null;
  readonly isCurrentModalTokenValid: boolean;
  readonly modalTokenStatusText: string;
  seApiKey: string;
  seApiSecret: string;
  modalTokenInput: string;
  readonly arasBookmarkletUrl: SafeUrl;
  arasEmail: string;
  arasPassword: string;
  isCapturingBrowserToken: boolean;
  browserCaptureStatus: string | null;
  isConnectingCarrier: boolean;
  navlungoShippingConfig: NavlungoShippingConfigViewDto | null;
  isTestingNavlungoShipping: boolean;
  isSavingNavlungoShipping: boolean;
  showNavlungoSenderForm: boolean;
  navlungoShippingForm: {
    environment: 'Qa' | 'Production';
    clientId: string;
    clientSecret: string;
    sender: NavlungoShippingSenderAddressDto;
  };
  navlungoStoreStatus: NavlungoStoreStatusDto | null;
  navlungoStores: NavlungoStoreItemDto[];
  isLoadingNavlungoOAuth: boolean;
  showNavlungoCreateStoreForm: boolean;
  isCreatingNavlungoStore: boolean;
  showLegacyNavlungoPortalFallback: boolean;
  newNavlungoStoreForm: {
    name: string;
    type: 'Individual' | 'Corporate';
    companyName: string;
    taxOffice: string;
    identificationNumber: string;
    contactName: string;
    contactPhone: string;
    contactMail: string;
    countryCode: string;
    city: string;
    town: string;
    postalCode: string;
    firstLine: string;
    secondLine: string;
  };
  isShiptomoreModalOpen: boolean;
  stmClientId: string;
  stmClientSecret: string;
  stmStatusText: string;
  stmStatusKind: 'ok' | 'danger' | 'muted' | 'info';
  isTestingShiptomore: boolean;
  isSecretMasked: boolean;
  isArasTemplateModalOpen: boolean;
  closeSessionModal(): void;
  triggerArasBrowserCapture(interactive: boolean): void;
  openNavlungoApiKeysPortal(): void;
  testNavlungoShippingApi(): void;
  saveNavlungoShippingApi(): void;
  deleteNavlungoShippingApi(): void;
  getNavlungoStoreBadge(): { text: string; color: string; bg: string };
  connectNavlungoOAuth(): void;
  refreshNavlungoStoreToken(): void;
  disconnectNavlungoStoreApi(): void;
  onSelectNavlungoStore(storeId: string): void;
  submitCreateNavlungoStore(): void;
  openNavlungoPortal(): void;
  pasteAndConnectNavlungoFromClipboard(): void;
  testCarrierConnection(): void;
  saveCarrierSession(): void;
  closeShiptomoreModal(): void;
  openShiptomorePortal(): void;
  testShiptomore(): void;
  saveShiptomore(): void;
  forgetShiptomore(): void;
  closeArasTemplateModal(): void;
  syncCapturedTemplates(): void;
}

@Component({
  selector: 'app-orders-carrier-modals',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  templateUrl: './orders-carrier-modals.component.html',
  styleUrls: ['./orders-carrier-modals.component.css']
})
export class OrdersCarrierModalsComponent {
  @Input({ required: true }) vm!: OrdersCarrierModalsVm;
}
