import {ReportEntity} from './report-entity';
import {LlmModelEntity} from './llm-model-entity';

export interface LlmUsageGroupEntity {
  report?: ReportEntity;
  model?: LlmModelEntity;
  inputTokens: number;
  outputTokens: number;
  totalCost: number;
  totalRequests: number;
}
