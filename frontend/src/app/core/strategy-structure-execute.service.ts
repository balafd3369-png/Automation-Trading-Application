import { Injectable, signal } from '@angular/core';

import { StrategyLiveRecommendation, StrategyRecommendationOptionContract } from './strategies.models';
import { StrategyStructureExecuteFeedback } from './strategy-structure-execute.util';

export interface StrategyStructureExecuteContext {
  rec: StrategyLiveRecommendation;
  contract: StrategyRecommendationOptionContract;
  step: 'preview' | 'executing' | 'result';
  busy: boolean;
  result: StrategyStructureExecuteFeedback | null;
  error: string | null;
}

@Injectable({ providedIn: 'root' })
export class StrategyStructureExecuteService {
  private readonly state = signal<StrategyStructureExecuteContext | null>(null);

  readonly view = this.state.asReadonly();

  open(rec: StrategyLiveRecommendation, contract: StrategyRecommendationOptionContract): void {
    this.state.set({
      rec,
      contract,
      step: 'preview',
      busy: false,
      result: null,
      error: null,
    });
  }

  close(): void {
    this.state.set(null);
  }

  setExecuting(): void {
    const cur = this.state();
    if (!cur) {
      return;
    }
    this.state.set({ ...cur, step: 'executing', busy: true, error: null });
  }

  setResult(result: StrategyStructureExecuteFeedback): void {
    const cur = this.state();
    if (!cur) {
      return;
    }
    this.state.set({ ...cur, step: 'result', busy: false, result, error: null });
  }

  setError(message: string): void {
    const cur = this.state();
    if (!cur) {
      return;
    }
    this.state.set({ ...cur, step: 'result', busy: false, error: message, result: null });
  }
}