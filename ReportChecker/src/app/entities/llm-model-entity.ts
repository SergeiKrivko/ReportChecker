import {LlmReasoningEffort} from '../services/api-client';

export interface LlmModelEntity {
  id: string;
  displayName?: string;
  /** Цена за 1M входных токенов, ₽. */
  inputPriceRubPerMillion?: number;
  /** Цена за 1M выходных токенов, ₽. */
  outputPriceRubPerMillion?: number;
  defaultReasoningLevel?: LlmReasoningEffort;
  isRecommended?: boolean;
}
