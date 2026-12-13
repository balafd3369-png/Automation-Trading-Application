import { DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, Input } from '@angular/core';

import { StrategyRecommendationLeg } from '../core/strategies.models';

@Component({
  selector: 'app-strategy-recommendation-preview',
  standalone: true,
  imports: [DecimalPipe],
  templateUrl: './strategy-recommendation-preview.component.html',
  styleUrl: './strategy-recommendation-preview.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StrategyRecommendationPreviewComponent {
  @Input() strategyName = '';
  @Input() headline = '';
  @Input() structureSummary: string[] = [];
  @Input() legs: StrategyRecommendationLeg[] = [];
  @Input() multiLeg = false;
  @Input() primaryLegIndex: number | null = null;
  /** Shorter layout for options workbench rows. */
  @Input() compact = false;
  @Input() showTicketNote = false;

  legRows(): StrategyRecommendationLeg[] {
    return this.legs.length > 0 ? this.legs : [];
  }

  summaryTitle(): string {
    if (this.structureSummary.length > 0) {
      return this.structureSummary[0];
    }
    return this.strategyName;
  }

  summaryLegLines(): string[] {
    if (this.structureSummary.length > 1) {
      return this.structureSummary.slice(1);
    }
    return this.legs.map(
      (leg) =>
        `${leg.side} ${leg.underlying}${leg.optionRight ? ' ' + leg.optionRight : ''}${
          leg.strike != null ? ' ' + leg.strike : ''
        }`,
    );
  }

  isPrimaryLeg(index: number): boolean {
    return this.primaryLegIndex != null && index === this.primaryLegIndex;
  }
}