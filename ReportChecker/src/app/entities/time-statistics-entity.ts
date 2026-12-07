import {Moment} from 'moment';

export interface LlmUsageIntervalEntity {
  startTime: Moment;
  endTime: Moment;
  inputTokens: number;
  outputTokens: number;
  totalCost: number;
  totalRequests: number;
}
