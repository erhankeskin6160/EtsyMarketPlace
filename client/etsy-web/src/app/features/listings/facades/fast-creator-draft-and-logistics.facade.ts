import type {
  EtsyReturnPolicyDto,
  FastCreatorDraftDetailDto,
  FastCreatorDraftSummaryDto,
  SaveFastCreatorDraftRequestDto
} from '../../../core/services/etsy-api.service';
import type { AiShippingContext } from '../../../core/services/etsy-listing-ai.service';
import type {
  FastCreatorDraft,
  GalleryImage,
  SavedFastCreatorDraft
} from '../fast-creator.component';

export type FastCreatorTranslateFn = (key: string, params?: Record<string, unknown>) => string;

export interface ShippingProfileSummaryLike {
  id: number;
  title: string;
  minDays?: number;
  maxDays?: number;
  minDeliveryDays?: number;
  maxDeliveryDays?: number;
  deliveryDaysDisplay?: string;
  processingDaysDisplay?: string;
  hasFreeShipping?: boolean;
  primaryCostDisplay?: string;
  originCountryIso?: string;
  mailClass?: string;
  destinationsSummary?: string;
}

export interface ReadinessStateSummaryLike {
  id: number;
  title: string;
  minDays?: number;
  maxDays?: number;
  state?: string;
  unit?: string;
}

export function formatShippingProfileOption(
  prof: ShippingProfileSummaryLike,
  translate: FastCreatorTranslateFn
): string {
  const parts: string[] = [];
  const deliverySuffix = translate('listings.fastCreator.messages.spDeliveryDaysSuffix');
  let duration = '';
  if (prof.minDeliveryDays && prof.maxDeliveryDays) {
    duration =
      prof.minDeliveryDays === prof.maxDeliveryDays
        ? `${prof.minDeliveryDays} ${deliverySuffix}`
        : `${prof.minDeliveryDays}-${prof.maxDeliveryDays} ${deliverySuffix}`;
  } else {
    duration = prof.deliveryDaysDisplay || prof.processingDaysDisplay || '';
  }
  if (duration) {
    parts.push(duration);
  }
  const costLabel = prof.hasFreeShipping
    ? translate('listings.fastCreator.messages.spFreeLabel')
    : prof.primaryCostDisplay || '';
  if (costLabel) {
    parts.push(costLabel);
  }
  const name = (prof.title || '').trim();
  if (name) {
    parts.push(name);
  }
  if (parts.length === 0) {
    return `${translate('listings.fastCreator.messages.spNoDurationFallback')} (#${prof.id})`;
  }
  return parts.join(' · ');
}

export function formatReadinessStateOption(
  rState: ReadinessStateSummaryLike,
  translate: FastCreatorTranslateFn
): string {
  const min = Number(rState.minDays ?? 0);
  const max = Number(rState.maxDays ?? 0);
  const isWeeks = (rState.unit || '').toLowerCase() === 'weeks';
  const unitLabel = isWeeks
    ? translate('listings.fastCreator.messages.rsUnitWeeks')
    : translate('listings.fastCreator.messages.rsUnitDays');
  const prepSuffix = translate('listings.fastCreator.messages.rsPrepSuffix');
  const stateLabel =
    (rState.state || '').toLowerCase() === 'made_to_order'
      ? translate('listings.fastCreator.messages.rsMadeToOrderShort')
      : (rState.state || '').toLowerCase() === 'ready_to_ship'
        ? translate('listings.fastCreator.messages.rsReadyToShipShort')
        : '';

  if (min > 0 || max > 0) {
    const range =
      min > 0 && max > 0
        ? min === max
          ? `${min} ${unitLabel}`
          : `${min}-${max} ${unitLabel}`
        : `${max || min} ${unitLabel}`;
    return stateLabel ? `${range} ${prepSuffix} · ${stateLabel}` : `${range} ${prepSuffix}`;
  }

  return rState.title || translate('listings.fastCreator.messages.readinessFallback', { id: rState.id });
}

export function buildSuggestedShippingProfileTitle(input: {
  originCountry: string;
  destinationKey: string;
  minDeliveryDays: number;
  maxDeliveryDays: number;
  freeShipping: boolean;
  primaryCost: number;
}): string {
  const min = Math.max(1, Number(input.minDeliveryDays) || 3);
  const max = Math.max(min, Number(input.maxDeliveryDays) || 7);
  const daysText = min === max ? `${min}d` : `${min}-${max}d`;
  const costText =
    input.freeShipping || Number(input.primaryCost) === 0
      ? 'Free'
      : `$${Number(input.primaryCost || 0).toFixed(0)}`;
  const destCode = input.destinationKey.startsWith('country:')
    ? input.destinationKey.replace('country:', '')
    : input.destinationKey === 'region:eu'
      ? 'EU'
      : input.destinationKey === 'region:non_eu'
        ? 'Non-EU'
        : 'Global';
  return `${input.originCountry}-${destCode} ${daysText} ${costText}`;
}

export function buildShippingAiContext(input: {
  listingType: 'physical' | 'digital';
  shippingProfilesList: ShippingProfileSummaryLike[];
  selectedShippingProfileId: number | null;
  readinessStatesList: ReadinessStateSummaryLike[];
  selectedReadinessStateId: number | null;
  returnPoliciesList: EtsyReturnPolicyDto[];
  selectedReturnPolicyId: number | null;
}): AiShippingContext {
  if (input.listingType === 'digital') {
    return { isDigital: true };
  }

  const profile =
    input.shippingProfilesList.find(p => p.id === Number(input.selectedShippingProfileId)) ??
    input.shippingProfilesList[0];
  const readiness =
    input.readinessStatesList.find(r => r.id === Number(input.selectedReadinessStateId)) ??
    input.readinessStatesList[0];
  const returnPolicy =
    input.returnPoliciesList.find(rp => rp.returnPolicyId === Number(input.selectedReturnPolicyId)) ??
    input.returnPoliciesList[0];

  let minProcessingDays: number | null = null;
  let maxProcessingDays: number | null = null;
  let processingTimeUnit: string = readiness?.unit || 'business_days';

  if (readiness && ((readiness.minDays ?? 0) > 0 || (readiness.maxDays ?? 0) > 0)) {
    minProcessingDays = readiness.minDays ?? null;
    maxProcessingDays = readiness.maxDays ?? null;
  } else if (profile && ((profile.minDays ?? 0) > 0 || (profile.maxDays ?? 0) > 0)) {
    minProcessingDays = profile.minDays ?? null;
    maxProcessingDays = profile.maxDays ?? null;
  } else {
    const readinessMatch = readiness?.title?.match(/(\d+)\s*[-–]\s*(\d+)/);
    const displayMatch = profile?.processingDaysDisplay?.match(/(\d+)\s*[-–]\s*(\d+)/);
    // i18n-allow-tr-start
    const titleMatch = profile?.title?.match(
      /(\d+)\s*[-–]\s*(\d+)\s*(?:iş günü|gün|business\s*days?|days?|hafta|weeks?)/i
    );
    // i18n-allow-tr-end
    const matched = readinessMatch || displayMatch || titleMatch;
    if (matched) {
      minProcessingDays = Number(matched[1]);
      maxProcessingDays = Number(matched[2]);
      // i18n-allow-tr-start
      if (/hafta|week/i.test(matched[0]) || (readiness?.title && /hafta|week/i.test(readiness.title))) {
        // i18n-allow-tr-end
        processingTimeUnit = 'weeks';
      }
    }
  }

  let returnPolicySummary: string | undefined;
  if (returnPolicy) {
    const deadlineText =
      returnPolicy.returnDeadline && returnPolicy.returnDeadline > 0
        ? ` within ${returnPolicy.returnDeadline} days`
        : '';
    if (returnPolicy.acceptsReturns && returnPolicy.acceptsExchanges) {
      returnPolicySummary = `Returns and exchanges accepted${deadlineText}`;
    } else if (returnPolicy.acceptsReturns) {
      returnPolicySummary = `Returns accepted${deadlineText}`;
    } else if (returnPolicy.acceptsExchanges) {
      returnPolicySummary = `Exchanges accepted${deadlineText}`;
    } else {
      returnPolicySummary = 'Returns and exchanges are not accepted';
    }
  }

  return {
    isDigital: false,
    profileId: profile?.id ?? input.selectedShippingProfileId,
    profileTitle: profile?.title,
    minProcessingDays,
    maxProcessingDays,
    processingDaysDisplay: profile?.processingDaysDisplay,
    readinessState: readiness?.state,
    readinessTitle: readiness?.title,
    minDeliveryDays: profile?.minDeliveryDays ?? null,
    maxDeliveryDays: profile?.maxDeliveryDays ?? null,
    processingTimeUnit,
    hasFreeShipping: profile?.hasFreeShipping ?? false,
    originCountryIso: profile?.originCountryIso,
    mailClass: profile?.mailClass,
    destinationsSummary: profile?.destinationsSummary,
    returnPolicySummary
  };
}

export function sanitizeMaterialsForPayload(raw: string): string[] {
  if (!raw) return [];
  return raw
    .split(/[,;\n]/)
    .map(m => m.trim())
    .filter(m => m.length > 0)
    .map(m =>
      m
        .replace(/[&]/g, ' and ')
        .replace(/[/\\|_+()[\]{}*•"':;.,!?\-–—]/g, ' ')
        .replace(/\s+/g, ' ')
        .trim()
    )
    .filter(m => m.length > 0)
    .slice(0, 13);
}

export function computeEditImagesSignature(galleryImages: GalleryImage[]): string {
  return galleryImages.map((img, idx) => `${idx + 1}:${img.serverImageId || 'new:' + img.id}`).join('|');
}

export function computeEditAltTextsSignature(galleryImages: GalleryImage[]): string {
  return galleryImages.map(img => `${img.serverImageId || img.id}:${(img.altText || '').trim()}`).join('|');
}

export function serverDraftFingerprint(draft: FastCreatorDraft): string {
  const { savedAt: _savedAt, savedDraftId: _savedDraftId, ...content } = draft;
  return JSON.stringify({
    ...content,
    galleryImages: (content.galleryImages || []).map(image => ({
      ...image,
      url: image.serverImageId ? '' : image.url
    }))
  });
}

export function encodeDraftForServer(
  id: string,
  draft: FastCreatorDraft,
  translate: FastCreatorTranslateFn
): {
  serverDraft: FastCreatorDraft;
  request: SaveFastCreatorDraftRequestDto;
  uploadedImages: SaveFastCreatorDraftRequestDto['images'];
} {
  const images: SaveFastCreatorDraftRequestDto['images'] = [];
  const galleryImages = draft.galleryImages.map(image => {
    const dataUrlMatch = /^data:(image\/[a-z0-9.+-]+);base64,([\s\S]+)$/i.exec(image.url);
    if (dataUrlMatch) {
      const serverImageId = image.serverImageId || image.id;
      images.push({
        imageId: serverImageId,
        fileName: image.name,
        contentType: dataUrlMatch[1],
        base64Data: dataUrlMatch[2]
      });
      return { ...image, url: '', serverImageId };
    }

    if (image.serverImageId) {
      return { ...image, url: '', serverImageId: image.serverImageId };
    }

    if (image.url.startsWith('data:') || !image.url) {
      throw new Error(translate('listings.fastCreator.savedDrafts.imageDataMissing'));
    }

    return { ...image, serverImageId: undefined };
  });

  const serverDraft: FastCreatorDraft = {
    ...draft,
    savedDraftId: id,
    galleryImages
  };
  const request: SaveFastCreatorDraftRequestDto = {
    name: draft.title.trim() || translate('listings.fastCreator.savedDrafts.untitled'),
    draftJson: JSON.stringify(serverDraft),
    images
  };

  return { serverDraft, request, uploadedImages: images };
}

export function decodeServerDraftDetail(
  detail: FastCreatorDraftDetailDto,
  translate: FastCreatorTranslateFn
): FastCreatorDraft {
  let parsed: unknown;
  try {
    parsed = JSON.parse(detail.draftJson);
  } catch {
    throw new Error(translate('listings.fastCreator.savedDrafts.serverLoadFailed'));
  }
  if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
    throw new Error(translate('listings.fastCreator.savedDrafts.serverLoadFailed'));
  }
  if (!Array.isArray(detail.images)) {
    throw new Error(translate('listings.fastCreator.savedDrafts.serverLoadFailed'));
  }
  const rawGalleryImages = (parsed as Record<string, unknown>)['galleryImages'];
  if (rawGalleryImages !== undefined && rawGalleryImages !== null && !Array.isArray(rawGalleryImages)) {
    throw new Error(translate('listings.fastCreator.savedDrafts.serverLoadFailed'));
  }
  const draft = parsed as FastCreatorDraft;
  const imageContents = new Map(detail.images.map(image => [image.imageId, image]));
  const galleryImages = (Array.isArray(rawGalleryImages) ? rawGalleryImages : []).map(rawImage => {
    if (!rawImage || typeof rawImage !== 'object' || Array.isArray(rawImage)) {
      throw new Error(translate('listings.fastCreator.savedDrafts.serverLoadFailed'));
    }
    const source = rawImage as Partial<GalleryImage>;
    if (
      typeof source.id !== 'string' ||
      typeof source.name !== 'string' ||
      (source.url !== undefined && typeof source.url !== 'string') ||
      (source.serverImageId !== undefined && typeof source.serverImageId !== 'string')
    ) {
      throw new Error(translate('listings.fastCreator.savedDrafts.serverLoadFailed'));
    }
    const image: GalleryImage = {
      id: source.id,
      name: source.name,
      url: source.url || '',
      isCover: !!source.isCover,
      altText: source.altText,
      serverImageId: source.serverImageId
    };
    if (!image.serverImageId) return { ...image };
    const storedImage = imageContents.get(image.serverImageId);
    if (!storedImage) {
      throw new Error(translate('listings.fastCreator.savedDrafts.serverImageMissing'));
    }
    return {
      ...image,
      url: `data:${storedImage.contentType};base64,${storedImage.data}`
    };
  });

  return { ...draft, savedDraftId: detail.id, galleryImages };
}

export function mergeSavedDraftLists(
  localDrafts: SavedFastCreatorDraft[],
  serverDraftSummaries: Map<string, FastCreatorDraftSummaryDto>,
  formatTime: (date: Date) => string
): SavedFastCreatorDraft[] {
  const merged = localDrafts.map(localDraft => {
    const summary = serverDraftSummaries.get(localDraft.id);
    return summary
      ? {
          ...localDraft,
          name: summary.name,
          savedAt: formatTime(new Date(summary.updatedAtUtc)),
          createdAtUtc: summary.createdAtUtc,
          updatedAtUtc: summary.updatedAtUtc
        }
      : localDraft;
  });
  const includedIds = new Set(merged.map(draft => draft.id));

  for (const summary of serverDraftSummaries.values()) {
    if (includedIds.has(summary.id)) continue;
    merged.push({
      id: summary.id,
      name: summary.name,
      savedAt: formatTime(new Date(summary.updatedAtUtc)),
      createdAtUtc: summary.createdAtUtc,
      updatedAtUtc: summary.updatedAtUtc
    });
  }

  return merged;
}
