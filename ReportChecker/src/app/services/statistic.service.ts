import {computed, inject, Injectable} from '@angular/core';
import {ApiClient, LlmUsageGroup, LlmUsageInterval, LlmUsageIntervalGrain} from './api-client';
import moment, {Moment} from 'moment';
import {LlmUsageIntervalEntity} from '../entities/time-statistics-entity';
import {patchState, signalState} from '@ngrx/signals';
import {toObservable} from '@angular/core/rxjs-interop';
import {combineLatest, map, switchMap, tap} from 'rxjs';
import {LlmUsageGroupEntity} from '../entities/llm-usage-group-entity';
import {LlmModelEntity} from '../entities/llm-model-entity';
import {ReportEntity} from '../entities/report-entity';
import {ReportsService} from './reports.service';

interface StatisticsStore {
  startDay: Moment;
  endDay: Moment;
  grain: LlmUsageIntervalGrain;
  timeChart: LlmUsageIntervalEntity[];
  usageGroups: LlmUsageGroupEntity[];
}

/** До двух суток показываем часы, до 92 дней — дни, дальше — недели. */
const HOUR_GRAIN_MAX_DAYS = 2;
const DAY_GRAIN_MAX_DAYS = 92;

const INITIAL_START = moment().startOf('day').add(-29, 'day');
const INITIAL_END = moment().startOf('day').add(1, 'day');

export const resolveGrain = (startDay: Moment, endDay: Moment): LlmUsageIntervalGrain => {
  const days = endDay.diff(startDay, 'days');
  if (days <= HOUR_GRAIN_MAX_DAYS)
    return LlmUsageIntervalGrain.Hour;
  if (days <= DAY_GRAIN_MAX_DAYS)
    return LlmUsageIntervalGrain.Day;
  return LlmUsageIntervalGrain.Week;
};

@Injectable({
  providedIn: 'root',
})
export class StatisticService {
  private readonly apiClient = inject(ApiClient);
  private readonly reportsService = inject(ReportsService);
  private readonly timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone;

  private readonly store$$ = signalState<StatisticsStore>({
    startDay: INITIAL_START,
    endDay: INITIAL_END,
    grain: resolveGrain(INITIAL_START, INITIAL_END),
    timeChart: [],
    usageGroups: [],
  });

  private readonly range$$ = computed(() => ({
    startDay: this.store$$.startDay(),
    endDay: this.store$$.endDay(),
    grain: this.store$$.grain(),
  }));

  readonly startDay$ = toObservable(this.store$$.startDay);
  readonly endDay$ = toObservable(this.store$$.endDay);
  readonly grain$ = toObservable(this.store$$.grain);
  readonly timeChart$ = toObservable(this.store$$.timeChart);
  readonly barChart$ = toObservable(this.store$$.usageGroups);

  selectRange(startDay: Moment, endDay: Moment) {
    patchState(this.store$$, {startDay, endDay, grain: resolveGrain(startDay, endDay)});
  };

  loadStatistics$ = combineLatest([toObservable(this.range$$), this.reportsService.reports$, this.reportsService.models$]).pipe(
    switchMap(([range, reports, models]) => {
      return combineLatest([
        this.apiClient.timeUsage(range.startDay, range.endDay, undefined, undefined, range.grain, this.timeZone).pipe(
          map(e => e.map(timeUsageToEntity)),
          tap(timeIntervals => {
            patchState(this.store$$, {timeChart: timeIntervals});
          })
        ),
        this.apiClient.usage(range.startDay, range.endDay).pipe(
          map(e => e.map(e => usageGroupToEntity(e, models, reports))),
          tap(groups => {
            patchState(this.store$$, {usageGroups: groups});
          })
        )
      ]);
    }),
  );
}

const timeUsageToEntity = (dto: LlmUsageInterval): LlmUsageIntervalEntity => ({
  startTime: dto.startTime,
  endTime: dto.endTime,
  inputTokens: dto.inputTokens ?? 0,
  outputTokens: dto.outputTokens ?? 0,
  totalCost: dto.totalCost ?? 0,
  totalRequests: dto.totalRequests ?? 0,
});

const usageGroupToEntity = (dto: LlmUsageGroup, models?: LlmModelEntity[], reports?: ReportEntity[]): LlmUsageGroupEntity => ({
  model: models?.find(e => e.id == dto.modelId),
  report: reports?.find(e => e.id == dto.reportId),
  inputTokens: dto.inputTokens ?? 0,
  outputTokens: dto.outputTokens ?? 0,
  totalCost: dto.totalCost ?? 0,
  totalRequests: dto.totalRequests ?? 0,
});
