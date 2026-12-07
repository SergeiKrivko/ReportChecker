import {Moment} from 'moment';

/** Бесплатный тариф: не задаёт базовое значение шкалы (x1 — самый дешёвый платный тариф). */
export const FREE_PLAN_ID = '00000000-0000-0000-0000-000000000000';

export interface SubscriptionPlanEntity {
  id: string;
  name?: string;
  description?: string;
  /** Недельный лимит стоимости проверок и комментариев, ₽. */
  costLimit: number;
  /** Коэффициент лимита относительно самого дешёвого платного тарифа (x1). */
  limitCoefficient?: number;
  tokensLimit: number;
  reportsLimit: number;
  createdAt?: Moment;
  deletedAt?: Moment;
  offers: SubscriptionOfferEntity[];
}

export interface SubscriptionOfferEntity {
  id: string;
  planId: string;
  price: number;
  months: number;
  createdAt?: Moment;
  deletedAt?: Moment;
}
