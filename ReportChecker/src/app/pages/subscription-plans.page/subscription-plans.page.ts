import {ChangeDetectionStrategy, Component, DestroyRef, inject, OnInit} from '@angular/core';
import {SubscriptionsService} from '../../services/subscriptions.service';
import {AsyncPipe} from '@angular/common';
import {TuiCardLarge, TuiList} from '@taiga-ui/layout';
import {takeUntilDestroyed} from '@angular/core/rxjs-interop';
import {TuiButton, TuiScrollbar} from '@taiga-ui/core';
import {RouterLink} from '@angular/router';
import {map} from 'rxjs';
import {withLimitCoefficients} from '../../helpers/subscription-limit-coefficients';
import {FREE_PLAN_ID} from '../../entities/subscription-plan-entity';

@Component({
  selector: 'app-subscription-plans.page',
  imports: [
    AsyncPipe,
    TuiCardLarge,
    TuiScrollbar,
    TuiList,
    TuiButton,
    RouterLink
  ],
  templateUrl: './subscription-plans.page.html',
  styleUrl: './subscription-plans.page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SubscriptionPlansPage implements OnInit {
  private readonly subscriptionsService = inject(SubscriptionsService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly plans$ = this.subscriptionsService.plans$.pipe(
    map(plans => withLimitCoefficients(plans)),
  );
  protected readonly current$ = this.subscriptionsService.current$;
  protected readonly freePlanId = FREE_PLAN_ID;

  ngOnInit() {
    this.subscriptionsService.loadPlans$.pipe(
      takeUntilDestroyed(this.destroyRef),
    ).subscribe();
  }

  protected formatCoefficient(value: number): string {
    return (Math.round(value * 100) / 100).toString().replace('.', ',');
  }

  protected index = 1;
}
