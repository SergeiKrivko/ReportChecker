import {LlmReasoningEffort} from '../services/api-client';

export interface LlmModelEntity {
  id: string;
  displayName?: string;
  /** Цена за 1M входных токенов, ₽. */
  inputPriceRubPerMillion?: number;
  /** Цена за 1M выходных токенов, ₽. */
  outputPriceRubPerMillion?: number;
  /** Модель по умолчанию — точка отсчёта коэффициентов (1/1). */
  isDefault?: boolean;
  /** Коэффициент цены запроса относительно модели по умолчанию. */
  relativeInputCoefficient?: number;
  /** Коэффициент цены ответа относительно модели по умолчанию. */
  relativeOutputCoefficient?: number;
  defaultReasoningLevel?: LlmReasoningEffort;
  isRecommended?: boolean;
}
