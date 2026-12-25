import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TranslocoDirective } from '@jsverse/transloco';
import { AiLogoComponent } from '../../../core/components/ai-logo.component';
import { AiSettingsService } from '../../../core/services/ai-settings.service';
import { CreateListingPersonalizationQuestionPayload } from '../../../core/services/etsy-api.service';
import {
  AiSuggestedPersonalizationQuestion,
  PrePublishAiAuditResult
} from '../../../core/services/etsy-listing-ai.service';
import { PrePublishConversionScore } from '../../../core/utils/pre-publish-conversion-scorer.util';

export interface FastCreatorScorecardPanelVm {
  prePublishScore: PrePublishConversionScore | null;
  isAuditingConversion: boolean;
  isGeneratingAll: boolean;
  isGeneratingTitle: boolean;
  isGeneratingTags: boolean;
  isGeneratingDesc: boolean;
  deepConversionAudit: PrePublishAiAuditResult | null;
  isGeneratingAttributes: boolean;
  isLoadingTaxonomyProperties: boolean;
  aiService: AiSettingsService;
  aiSuggestedPersonalizationQuestions: AiSuggestedPersonalizationQuestion[];
  personalizationQuestions: CreateListingPersonalizationQuestionPayload[];
  runDeepConversionAudit(): void;
  autoImproveWeakFieldsWithAi(): void;
  suggestAiAttributesAndPersonalization(): void;
  acceptAiPersonalizationSuggestion(index: number): void;
  dismissAiPersonalizationSuggestion(index: number): void;
  removePersonalizationQuestion(index: number): void;
  saveDraftToStorage(): void;
  onPersonalizationQuestionTypeChanged(question: CreateListingPersonalizationQuestionPayload): void;
  onPersonalizationRequiredChanged(question: CreateListingPersonalizationQuestionPayload): void;
  updatePersonalizationOptions(question: CreateListingPersonalizationQuestionPayload, rawOptions: string): void;
  addManualPersonalizationQuestion(): void;
}

@Component({
  selector: 'app-fast-creator-scorecard-panel',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective, AiLogoComponent],
  templateUrl: './fast-creator-scorecard-panel.component.html',
  styleUrls: ['./fast-creator-scorecard-panel.component.css']
})
export class FastCreatorScorecardPanelComponent {
  @Input({ required: true }) vm!: FastCreatorScorecardPanelVm;
}
