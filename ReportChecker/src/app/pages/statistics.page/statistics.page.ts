import {Component, computed, DestroyRef, inject, OnInit, signal} from '@angular/core';
import {TuiHint, TuiTextfield} from '@taiga-ui/core';
import {TuiInputDateRange, TuiSegmented} from '@taiga-ui/kit';
import {StatisticService} from '../../services/statistic.service';
import {FormControl, FormGroup, ReactiveFormsModule} from '@angular/forms';
import {TuiDay, TuiDayRange} from '@taiga-ui/cdk';
import {combineLatest, map, Observable, tap} from 'rxjs';
import {takeUntilDestroyed, toObservable} from '@angular/core/rxjs-interop';
import moment, {Moment} from 'moment';
import {TuiAxes, TuiBarChart, TuiRingChart} from '@taiga-ui/addon-charts';
import {AsyncPipe} from '@angular/common';
import {ReportsService} from '../../services/reports.service';
import {LlmUsageGroupEntity} from '../../entities/llm-usage-group-entity';
import {LlmUsageIntervalEntity} from '../../entities/time-statistics-entity';
import {LlmUsageIntervalGrain} from '../../services/api-client';

type UsageMode = 'input' | 'output' | 'total' | 'cost';

interface BarHint {
  title: string;
  value: string;
}

interface TimeBarsView {
  grain: LlmUsageIntervalGrain;
  columns: number[][];
  max: number;
  yLabels: string[];
  xLabels: (string | null)[];
  hints: BarHint[];
}

interface RingItemView {
  label: string;
  value: string;
}

interface RingView {
  values: number[];
  items: RingItemView[];
  totalLabel: string;
}

const MODES: readonly UsageMode[] = ['input', 'output', 'total', 'cost'];

const MODE_LABELS: Record<UsageMode, string> = {
  input: 'Входные',
  output: 'Выходные',
  total: 'Сумма',
  cost: 'Стоимость',
};

const GRAIN_LABELS: Record<LlmUsageIntervalGrain, string> = {
  [LlmUsageIntervalGrain.Hour]: 'по часам',
  [LlmUsageIntervalGrain.Day]: 'по дням',
  [LlmUsageIntervalGrain.Week]: 'по неделям',
};

const TOKEN_FORMAT = new Intl.NumberFormat('ru-RU');
const TOKEN_SHORT_FORMAT = new Intl.NumberFormat('ru-RU', {notation: 'compact', maximumFractionDigits: 1});
const PERCENT_FORMAT = new Intl.NumberFormat('ru-RU', {maximumFractionDigits: 1});

@Component({
  selector: 'app-statistics.page',
  imports: [
    TuiTextfield,
    TuiInputDateRange,
    ReactiveFormsModule,
    TuiAxes,
    TuiBarChart,
    TuiRingChart,
    TuiSegmented,
    AsyncPipe,
    TuiHint,
  ],
  templateUrl: './statistics.page.html',
  styleUrl: './statistics.page.scss',
})
export class StatisticsPage implements OnInit {
  private readonly statisticsService = inject(StatisticService);
  private readonly reportsService = inject(ReportsService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly control = new FormGroup({
    range: new FormControl<TuiDayRange>(new TuiDayRange(new TuiDay(2000, 1, 1), new TuiDay(2000, 1, 1))),
  });

  protected readonly modes = MODES;
  protected readonly modeLabels = MODE_LABELS;

  /** Выбранная метрика: входные токены, выходные, их сумма или деньги (показываем проценты). */
  protected readonly mode = signal<UsageMode>('total');
  protected readonly modeIndex = computed(() => MODES.indexOf(this.mode()));

  protected selectedReportIndex = 0;
  protected selectedModelIndex = 0;

  private readonly mode$ = toObservable(this.mode);

  ngOnInit() {
    combineLatest([this.statisticsService.startDay$, this.statisticsService.endDay$]).pipe(
      tap(([startDay, endDay]) => {
        const tuiStartDay = TuiDay.fromLocalNativeDate(startDay.toDate());
        // endDay — начало следующего дня (полуинтервал), в пикере же конец включительно.
        const tuiEndDay = TuiDay.fromLocalNativeDate(endDay.clone().subtract(1, 'day').toDate());

        if (tuiStartDay.daySame(this.control.value.range?.from ?? new TuiDay(2000, 1, 1))
          && tuiEndDay.daySame(this.control.value.range?.to ?? new TuiDay(2000, 1, 1)))
          return;

        this.control.setValue({
          range: new TuiDayRange(tuiStartDay, tuiEndDay),
        });
      }),
      takeUntilDestroyed(this.destroyRef),
    ).subscribe();

    this.control.valueChanges.pipe(
      tap(value => {
        if (!value.range)
          return;
        // Пикер хранит календарные дни включительно, а сервис — полуинтервал [начало, конец).
        const startDay = moment(value.range.from.toLocalNativeDate());
        const endDay = moment(value.range.to.toLocalNativeDate()).add(1, 'day');
        this.statisticsService.selectRange(startDay, endDay);
      }),
      takeUntilDestroyed(this.destroyRef),
    ).subscribe();

    this.reportsService.loadReports().pipe(
      takeUntilDestroyed(this.destroyRef),
    ).subscribe();
    this.reportsService.loadModels().pipe(
      takeUntilDestroyed(this.destroyRef),
    ).subscribe();
    this.statisticsService.loadStatistics$.pipe(
      takeUntilDestroyed(this.destroyRef),
    ).subscribe();
  }

  protected selectMode(index: number) {
    const mode = MODES[index];
    if (mode)
      this.mode.set(mode);
  }

  protected readonly timeView$: Observable<TimeBarsView> = combineLatest([
    this.statisticsService.timeChart$,
    this.statisticsService.grain$,
    this.mode$,
  ]).pipe(map(([intervals, grain, mode]) => this.buildTimeView(intervals, grain, mode)));

  protected readonly reportView$: Observable<RingView> = combineLatest([
    this.statisticsService.barChart$,
    this.mode$,
  ]).pipe(map(([groups, mode]) => {
    const items = new Map<string, { label: string; value: number }>();
    for (const group of groups) {
      if (!group.report)
        continue;
      const value = this.groupMetric(group, mode);
      const existing = items.get(group.report.id);
      if (existing)
        existing.value += value;
      else
        items.set(group.report.id, {label: group.report.name, value});
    }
    return this.buildRingView([...items.values()], mode);
  }));

  protected readonly modelView$: Observable<RingView> = combineLatest([
    this.statisticsService.barChart$,
    this.mode$,
  ]).pipe(map(([groups, mode]) => {
    const items = new Map<string, { label: string; value: number }>();
    for (const group of groups) {
      if (!group.model)
        continue;
      const value = this.groupMetric(group, mode);
      const existing = items.get(group.model.id);
      if (existing)
        existing.value += value;
      else
        items.set(group.model.id, {label: group.model.displayName ?? 'Без названия', value});
    }
    return this.buildRingView([...items.values()], mode);
  }));

  protected grainLabel(grain: LlmUsageIntervalGrain): string {
    return GRAIN_LABELS[grain];
  }

  protected reportCenter(view: RingView, index: number): RingItemView {
    return view.items[index] ?? {label: 'Все отчёты', value: view.totalLabel};
  }

  protected modelCenter(view: RingView, index: number): RingItemView {
    return view.items[index] ?? {label: 'Все модели', value: view.totalLabel};
  }

  private buildTimeView(intervals: LlmUsageIntervalEntity[], grain: LlmUsageIntervalGrain,
                        mode: UsageMode): TimeBarsView {
    const values = intervals.map(e => this.intervalMetric(e, mode));
    const total = values.reduce((sum, value) => sum + value, 0);
    const percents = values.map(value => total > 0 ? value / total * 100 : 0);
    const isCost = mode === 'cost';
    // В режиме стоимости столбцы — доли от общего расхода; шкала растянута до максимума,
    // чтобы форма распределения читалась, но на осях и в подсказках оставались только проценты.
    const maxPercent = Math.max(0, ...percents);
    const max = isCost ? (maxPercent > 0 ? maxPercent : 1) : Math.max(1, ...values);
    const labelStep = Math.max(1, Math.ceil(intervals.length / 8));

    return {
      grain,
      // TuiBarChart ожидает массив серий: одна серия из всех столбцов.
      columns: [(isCost ? percents : values)],
      max,
      yLabels: isCost
        ? ['0%', this.formatPercent(maxPercent / 2), this.formatPercent(maxPercent)]
        : [this.formatTokensShort(0), this.formatTokensShort(max / 2), this.formatTokensShort(max)],
      xLabels: intervals.map((interval, index) =>
        index % labelStep === 0 ? this.xLabel(interval.startTime, grain) : null),
      hints: intervals.map((interval, index) => ({
        title: this.intervalTitle(interval.startTime, grain),
        value: isCost
          ? `${this.formatPercent(percents[index])} от общего расхода`
          : `${this.formatTokens(values[index])} ${this.tokenSuffix(mode)}`,
      })),
    };
  }

  private buildRingView(items: { label: string; value: number }[], mode: UsageMode): RingView {
    const positive = items.filter(e => e.value > 0).sort((a, b) => b.value - a.value);
    const total = positive.reduce((sum, e) => sum + e.value, 0);
    const percents = positive.map(e => total > 0 ? e.value / total * 100 : 0);

    return {
      values: mode === 'cost' ? percents : positive.map(e => e.value),
      items: positive.map((e, index) => ({
        label: e.label,
        value: mode === 'cost' ? this.formatPercent(percents[index]) : this.formatTokens(e.value),
      })),
      totalLabel: mode === 'cost' ? this.formatPercent(total > 0 ? 100 : 0) : this.formatTokens(total),
    };
  }

  private groupMetric(group: LlmUsageGroupEntity, mode: UsageMode): number {
    switch (mode) {
      case 'input':
        return group.inputTokens;
      case 'output':
        return group.outputTokens;
      case 'total':
        return group.inputTokens + group.outputTokens;
      case 'cost':
        return group.totalCost;
    }
  }

  private intervalMetric(interval: LlmUsageIntervalEntity, mode: UsageMode): number {
    switch (mode) {
      case 'input':
        return interval.inputTokens;
      case 'output':
        return interval.outputTokens;
      case 'total':
        return interval.inputTokens + interval.outputTokens;
      case 'cost':
        return interval.totalCost;
    }
  }

  private tokenSuffix(mode: UsageMode): string {
    switch (mode) {
      case 'input':
        return 'вх. токенов';
      case 'output':
        return 'вых. токенов';
      default:
        return 'токенов';
    }
  }

  private xLabel(start: Moment, grain: LlmUsageIntervalGrain): string {
    switch (grain) {
      case LlmUsageIntervalGrain.Hour:
        return start.format('HH:00');
      case LlmUsageIntervalGrain.Day:
      case LlmUsageIntervalGrain.Week:
        return start.format('DD.MM');
    }
  }

  private intervalTitle(start: Moment, grain: LlmUsageIntervalGrain): string {
    switch (grain) {
      case LlmUsageIntervalGrain.Hour: {
        const end = start.clone().add(1, 'hour');
        const sameDay = start.isSame(end, 'day');
        return `${start.format('DD.MM.YYYY, HH:00')}–${end.format(sameDay ? 'HH:00' : 'DD.MM HH:00')}`;
      }
      case LlmUsageIntervalGrain.Day:
        return start.format('DD.MM.YYYY');
      case LlmUsageIntervalGrain.Week:
        return `${start.format('DD.MM')}–${start.clone().add(6, 'days').format('DD.MM.YYYY')}`;
    }
  }

  private formatTokens(value: number): string {
    return TOKEN_FORMAT.format(Math.round(value));
  }

  private formatTokensShort(value: number): string {
    return TOKEN_SHORT_FORMAT.format(Math.round(value));
  }

  private formatPercent(value: number): string {
    return `${PERCENT_FORMAT.format(value)}%`;
  }
}
