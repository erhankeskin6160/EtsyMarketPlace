import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { TranslocoDirective } from '@jsverse/transloco';
import {
  CreateListingPersonalizationQuestionPayload,
  EtsyListingVideoDto
} from '../../../core/services/etsy-api.service';

export interface CreatedListingModalResult {
  listingId: number;
  url: string;
  state?: string;
  uploadedImages?: number;
  message?: string;
  title?: string;
  price?: number;
  quantity?: number;
  variationImagesCount?: number;
  attributesUpdatedCount?: number;
  attributesWarning?: string | null;
  personalizationQuestionsCount?: number;
  personalizationWarning?: string | null;
  activationWarning?: string | null;
  videoStatus?: 'none' | 'uploading' | 'uploaded' | 'error';
  videoProgress?: number;
  videoError?: string | null;
  uploadedVideo?: EtsyListingVideoDto | null;
}

export interface FastCreatorPublishModalsVm {
  isStudioPickerOpen: boolean;
  studioPool: string[];
  isPreviewModalOpen: boolean;
  galleryImages: Array<{ url: string }>;
  title: string;
  effectivePrice: number;
  effectiveQuantity: number;
  usdTryRate: number;
  description: string;
  personalizationQuestions: CreateListingPersonalizationQuestionPayload[];
  tags: string[];
  isPublishSuccessModalOpen: boolean;
  isUploadingVideo: boolean;
  isActivatingListing: boolean;
  createdListingResult: CreatedListingModalResult | null;
  closeStudioGalleryPicker(): void;
  pickFromStudio(url: string): void;
  closePreviewModal(): void;
  closeSuccessModal(): void;
  retryPendingVideoUpload(): void;
  activateListingNow(listingId: number | undefined): void;
}

@Component({
  selector: 'app-fast-creator-publish-modals',
  standalone: true,
  imports: [CommonModule, TranslocoDirective],
  templateUrl: './fast-creator-publish-modals.component.html',
  styleUrls: ['./fast-creator-publish-modals.component.css']
})
export class FastCreatorPublishModalsComponent {
  @Input({ required: true }) vm!: FastCreatorPublishModalsVm;
}
