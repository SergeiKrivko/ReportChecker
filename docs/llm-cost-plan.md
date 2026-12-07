# План: хранить стоимость LLM в деньгах, а не в «токенах»

Статус: предложение к согласованию. Код пока не менялся.
Дата: 2026-12-07.

## 0. Коротко

Сейчас `LlmUsages.TotalTokens` и `SubscriptionPlans.TokensLimit` — это **не токены**, а деньги
в единицах `1 / 10 000 ₽` (0,0001 ₽). Название «токены» было выбрано, чтобы не показывать
пользователю рублёвый лимит, но в БД и API оно превратилось в ложь: с этими числами нельзя
работать как с деньгами, их нельзя сравнивать с реальными токенами, а любое изменение курса
единицы требует пересчёта всех данных.

Предлагается: **в БД и домене хранить деньги (микрорубли, `bigint`) и реальные токены
раздельно**, а «токены/кредиты» оставить только как единицу отображения на границе API.
Миграция — расширяющая (expand/contract), без потери данных и с возможностью откатить образ.

---

## 1. Что сейчас (проверено по коду и по production-БД)

### 1.1. Как пишется расход

`Api/AiAgent/AiAgent.cs`, `DisposeAsync`:

```csharp
InputTokens  = _usage.InputTokens,   // настоящие токены из ответа OpenAI-совместимого API
OutputTokens = _usage.OutputTokens,  // настоящие токены
// TotalTokens = (int)(_usage.InputTokens * _model.InputCoefficient +
// _usage.OutputTokens * _model.OutputCoefficient),
TotalTokens  = (int)(_usage.TotalMoney * 10000), // <-- деньги, 1 единица = 0,0001 ₽
TotalRequests = _usage.TotalRequests,
```

`_usage.TotalMoney` — это `$.cost_rub` из ответа провайдера (`Api/AiAgent/Internals/ChatUsage.cs`),
то есть **реальная стоимость запроса в рублях**. Формула через коэффициенты закомментирована;
коэффициенты модели — это `цена за 1M токенов / 100` (см. §1.3).

Одна строка `LlmUsages` — агрегат за одну операцию агента (проверка, комментарий, инструкция),
а не за один HTTP-запрос.

### 1.2. Факты из production (снимок 2026-12-07)

| Показатель | Значение |
| --- | --- |
| Строк в `LlmUsages` | 201 |
| Сумма `TotalTokens` | 576 789 единиц = **57,6789 ₽** |
| Максимум в строке | 50 954 единицы = **5,0954 ₽** |
| Реальные токены (сумма) | 1 512 032 input + 421 352 output |
| Планы: Go / Plus / Pro | 400 000 / 1 600 000 / 3 000 000 единиц = **40 / 160 / 300 ₽** |
| Цены планов | 50 / 200 / 350 ₽ за месяц |
| Бесплатный тариф | 50 000 единиц = **5 ₽** (`Subscriptions__Free__Tokens=50000`) |

То есть лимит плана — это бюджет **закупочной** стоимости LLM (по `cost_rub` провайдера),
а не цена для пользователя. Именно поэтому показывать его в рублях не хотели: видна маржа.

### 1.3. Где ещё живёт та же единица

| Место | Что хранится | Смысл |
| --- | --- | --- |
| `LlmUsages.TotalTokens` (`int`) | `cost_rub * 10 000` | деньги, 0,0001 ₽ |
| `SubscriptionPlans.TokensLimit` (`int`) | то же | лимит денег |
| `Subscriptions:Free:Tokens` | то же | лимит бесплатного тарифа |
| `LlmModels.InputCoefficient` / `OutputCoefficient` (`double`) | `цена_за_1M / 100` | «единиц на реальный токен»; запасной источник цены, в расчётах уже не участвует |
| `BenchmarkRuns.TotalTokens` (`int`) | настоящие токены | корректно |
| `BenchmarkRuns.TotalCost` (`decimal`) | рубли | корректно — **это готовый образец целевой модели** |

Читатели единицы: `LlmUsageRepository` (все суммы), `SubscriptionService.GetTokensLimitAsync`
и расчёт скидки за неиспользованный лимит, `StatisticsController`, `SubscriptionPlansController`,
`LlmUsageGroup`/`LlmUsageInterval` и их DTO, веб-клиент (`plan.tokensLimit / 1000000` в
`subscription-plans.page.html`), Studio (`AuthButtonView.axaml` — подпись «Токены»).

### 1.4. Ограничения, которые нельзя сломать

1. Миграции применяются **автоматически при старте API** (`Api/Api/Program.cs:196`), поэтому
   новая миграция должна быть совместима с предыдущим образом API (откат контейнера).
2. Тесты репозиториев/сервисов гоняются на **SQLite** и фиксируют конкретную миграцию
   (`SubscriptionServiceTest` — `MigrateAsync("20260430100526_Payments")`). SQL в миграции
   должен быть переносимым, а агрегаты — переводимыми SQLite.
3. Веб-клиент, Studio, CLI и VS Code используют общий `Shared/ApiClient` и могут обновляться
   не одновременно с API. Ломать существующие JSON-поля нельзя.

---

## 2. Что именно плохо

1. **Имя врёт.** `TotalTokens` рядом с `InputTokens`/`OutputTokens` выглядит как сумма токенов,
   но это рубли. Любой новый разработчик/отчёт ошибётся.
2. **Деньги хранятся как целое с фиксированным курсом.** Курс `10 000` зашит в `AiAgent`,
   в конфиг и в UI (`/1000000`). Смена единицы или валюты = пересчёт всех строк.
3. **Точность и переполнение.** `(int)(money * 10000)` обрезает дробную часть (уже потеряно
   до 0,0001 ₽ на строку), а `int` переполняется на 214 748,35 ₽ в одной строке. Суммы тоже
   считаются в `int`.
4. **API смешивает понятия.** В статистике `totalTokens` — деньги, в бенчмарке `totalTokens` —
   настоящие токены. Одно имя, два смысла.
5. **Лимит плана нельзя задать в деньгах.** Админ вводит «400000», не понимая, что это 40 ₽;
   бесплатный тариф живёт в переменной окружения Portainer, а не в БД.
6. **Единица протекла в представление.** UI делит на 1 000 000, чтобы получить «M токенов»;
   смена формата лимита требует правок в шаблонах.
7. **Модельные коэффициенты — производная той же единицы.** `цена/100` не имеет смысла,
   если стоимость уже приходит готовой в `cost_rub`; они остались только как fallback для
   отображения цены.
8. **Нельзя посчитать реальные деньги.** Бухгалтерия/аналитика «сколько мы потратили» требует
   знать магическое 10 000; прямого поля с рублями нет.

---

## 3. Целевая модель

### 3.1. Деньги — целым числом в микрорублях

`1 ₽ = 1 000 000 микрорублей (micro-rub)`. Текущая единица = 0,0001 ₽ = **100 микрорублей**,
поэтому конвертация существующих данных — точное умножение на 100, без деления и округления.

Почему `bigint`, а не `numeric(18,6)`:

* суммы и группировки — целочисленные, без потери точности и без сюрпризов decimal;
* одинаково работает в PostgreSQL и в SQLite (тесты), где `Sum` по `decimal` не транслируется;
* максимум `long` — 9,2 · 10¹² ₽, переполнение исключено;
* в домене и API наружу отдаём `decimal` в рублях, так что «неудобство» видит только слой БД.

Альтернатива `numeric(18,6)` тоже допустима, но потребует либо перевода тестов на PostgreSQL,
либо клиентского суммирования. Рекомендация — `bigint`.

### 3.2. Целевая схема

```
LlmUsages
  InputTokens        int          реальные токены запроса          (без изменений)
  OutputTokens       int          реальные токены ответа           (без изменений)
  TotalRequests      int          число запросов                   (без изменений)
  CostMicroRub       bigint NULL  стоимость, микрорубли            (новое, = TotalTokens * 100)
  TotalTokens        int          legacy-единицы 0,0001 ₽          (удалить в фазе 2)

SubscriptionPlans
  CostLimitMicroRub  bigint NULL  лимит стоимости, микрорубли      (новое, = TokensLimit * 100)
  TokensLimit        int          legacy-единицы                   (удалить в фазе 2)
  ReportsLimit       int          без изменений

LlmModels                          (фаза 3, опционально)
  InputPriceRubPerMillion   decimal  цена за 1M input, ₽           (новое, = coefficient * 100)
  OutputPriceRubPerMillion  decimal  цена за 1M output, ₽          (новое)
  InputCoefficient/OutputCoefficient double  legacy                 (удалить позже)
```

Инварианты:

* `CostMicroRub` — единственный источник истины о деньгах;
* `InputTokens`/`OutputTokens` — единственный источник истины о токенах;
* слово «токены» не используется для денег ни в БД, ни в домене, ни в новых полях API.

### 3.3. Домен и конвертация

Домен оперирует `decimal` в рублях: `LlmUsage.CostRub`, `LlmUsageGroup.TotalCostRub`,
`LlmUsageInterval.TotalCostRub`, `SubscriptionPlan.CostLimitRub`, `Limit<decimal>`.

Один хелпер (например, `Api/Models/Money.cs`):

```csharp
public static class Money
{
    public const long MicroRubPerRub = 1_000_000;
    public const decimal LegacyUnitsPerRub = 10_000m; // только для обратной совместимости API

    public static long ToMicroRub(decimal rub) =>
        (long)decimal.Round(rub * MicroRubPerRub, MidpointRounding.AwayFromZero);

    public static decimal ToRub(long microRub) => microRub / (decimal)MicroRubPerRub;

    // Старое поведение: (int)(rub * 10000), т.е. отбрасывание дробной части.
    public static int ToLegacyUnits(long microRub) => (int)(microRub / 100);
    public static long FromLegacyUnits(int units) => units * 100L;
}
```

---

## 4. Миграция A — расширение (один релиз, без простоя)

### 4.1. Схема

EF-миграция `LlmCostStorage`:

```csharp
migrationBuilder.AddColumn<long>(
    name: "CostMicroRub", table: "LlmUsages", type: "bigint", nullable: true);

migrationBuilder.AddColumn<long>(
    name: "CostLimitMicroRub", table: "SubscriptionPlans", type: "bigint", nullable: true);

// Точное умножение, переносимое между PostgreSQL и SQLite.
migrationBuilder.Sql("""
    UPDATE "LlmUsages"
       SET "CostMicroRub" = "TotalTokens" * 100
     WHERE "CostMicroRub" IS NULL;

    UPDATE "SubscriptionPlans"
       SET "CostLimitMicroRub" = "TokensLimit" * 100
     WHERE "CostLimitMicroRub" IS NULL;
    """);
```

`Down()` — только удаление новых колонок; старые не трогаем.

### 4.2. Почему nullable и почему не удаляем старое сразу

* API стартует и накатывает миграцию до приёма запросов, но **откат образа** должен оставаться
  рабочим: старый код не знает о новых колонках, продолжает писать `TotalTokens`/`TokensLimit`.
* Поэтому в коде фазы 1 — **dual-write**: пишем и новое, и старое; читаем новое, а при `NULL`
  подставляем старое:

```csharp
// чтение (EF-выражение, транслируется в COALESCE)
e.CostMicroRub ?? e.TotalTokens * 100L

// запись
CostMicroRub = Money.ToMicroRub(_usage.TotalMoney),   // точные рубли
TotalTokens  = Money.ToLegacyUnits(CostMicroRub),     // для отката и старых клиентов
```

* После стабилизации (фаза 2) колонки `TotalTokens`/`TokensLimit` удаляются; API-поле
  `totalTokens` при этом остаётся вычисляемым из денег и ничего не теряет.

### 4.3. Что не теряется

| Данные | До | После |
| --- | --- | --- |
| Стоимость строки | `576789` ед. | `57 678 900` micro-rub |
| Перевод | — | `× 100`, точно, без деления |
| Лимит плана | `400000` ед. | `40 000 000` micro-rub |
| Реальные токены | `InputTokens`/`OutputTokens` | не трогаем |

Уже потерянную точность (обрезка `(int)` до 0,0001 ₽ на строку, ≤ 0,02 ₽ на всей базе)
из БД восстановить нельзя — только из биллинга провайдера. Это важно зафиксировать, чтобы
после миграции не искать «пропавшие копейки».

### 4.4. Суммы и лимиты

* `ILlmUsageRepository.GetTotalUsageAsync` возвращает `long` (micro-rub) или сразу `decimal`:
  `SumAsync(e => (long?)e.CostMicroRub ?? e.TotalTokens * 100L)`.
* `GetModelsUsageAsync` / `GetReportsUsageAsync` — сейчас **не используются** (мёртвый код);
  обновить типы или удалить.
* `GetUsageStatisticsAsync`, `GetTimeUsageAsync` — суммы `long`, в домен через `Money.ToRub`.
* `SubscriptionService`: `Limit<decimal>` в рублях; `CheckTokensLimitAsync` → `CheckCostLimitAsync`
  (старое имя оставить `[Obsolete]`-обёрткой на релиз).
* Расчёт скидки за неиспользованный лимит остаётся в рублях, но делить нужно на `Maximum > 0`
  (сейчас при нулевом лимите возможен `DivideByZeroException`).
* Бесплатный тариф: `Subscriptions:Free:CostRub` (в рублях), fallback —
  значение старого ключа `Subscriptions:Free:Tokens`, делённое на 10 000, на время перехода.

---

## 5. API — аддитивно, без ломки клиентов

Правило: старые поля остаются и **считаются из денег**; новые поля называются деньгами
и явными единицами. Генерируемые клиенты (`Shared/ApiClient`, `ReportChecker/src/app/services/api-client.ts`)
при добавлении полей не ломаются; регенерация — отдельным шагом.

### 5.1. Статистика

`GET /api/v1/statistics/usage`, `GET /api/v1/statistics/timeUsage`:

| Поле | Тип | Статус | Смысл |
| --- | --- | --- | --- |
| `totalTokens` | `int` | deprecated | legacy-единицы 0,0001 ₽; `Money.ToLegacyUnits(cost)` — для старых строк числа совпадают |
| `totalCost` | `decimal` | новое | стоимость в рублях |
| `totalRequests` | `int` | без изменений | число запросов |
| `inputTokens`, `outputTokens` | `int` | опционально | реальные токены (суммы по строкам) |

### 5.2. Подписка и планы

`GET /api/v1/subscriptions/current`:

| Поле | Тип | Статус | Смысл |
| --- | --- | --- | --- |
| `tokensLimit` | `{ current, maximum }` `int` | deprecated | credits (см. §6), совпадает с текущими числами |
| `creditsLimit` | `{ current, maximum }` `decimal` | новое | те же числа, но явно названы кредитами |
| `costLimit` | `{ current, maximum }` `decimal` | новое | рубли (для админа/владельца — см. §6) |

`GET /api/v1/subscriptions/plans`, `GET /{planId}`:

| Поле | Тип | Статус |
| --- | --- | --- |
| `tokensLimit` | `int` | deprecated, = credits |
| `creditsLimit` | `decimal` | новое |
| `costLimit` | `decimal` | новое, рубли |

`POST/PUT /api/v1/subscriptions/plans` (`CreateSubscriptionPlanDto`):

* старый `tokensLimit` (`int`) принимается и переводится в рубли по курсу кредита;
* новый `costLimit` (`decimal`, рубли) имеет приоритет;
* в БД пишутся оба представления (dual-write).

### 5.3. Модели (фаза 3)

Добавить `inputPriceRubPerMillion`/`outputPriceRubPerMillion` (`decimal`), оставив
`inputCoefficient`/`outputCoefficient` как deprecated. Это уберёт последнюю производную
«токеновой» единицы из API.

### 5.4. Совместимость

* Все изменения — только добавление JSON-полей и необязательных входных полей.
* Старый web/Studio/CLI видят прежние числа и работают без изменений.
* После регенерации клиентов новые поля доступны; удаление deprecated-полей — отдельный
  мажорный шаг, когда минимальные версии клиентов это допускают (см. §8).

---

## 6. Единица отображения: кредиты вместо рублей

Требование «не показывать лимит в рублях» сохраняем, но выносим его из хранилища в презентацию.

* В БД и домене — рубли (micro-rub).
* Наружу для пользователя — **кредиты**: `credits = cost / creditRate`, где
  `creditRate` — один конфиг-ключ (по умолчанию `0,0001 ₽`, т.е. текущая единица; числа
  на экране не меняются).
* Название «кредиты» честное: это не токены. Если продукт захочет другой масштаб (например,
  1 кредит = 0,01 ₽), меняется одна константа в конфиге, данные не пересчитываются.
* Внутренние/админские ответы могут отдавать `cost` в рублях; для пользовательских экранов
  достаточно `credits`.

Почему не оставлять «токены»: пользователь и так не может проверить курс, а название
продолжает вводить в заблуждение разработчиков и аналитику. «Кредит» — принятая в биллинге
абстрактная единица.

Альтернативы: (а) показывать рубли — максимально честно, но раскрывает закупочную стоимость
и маржу; (б) показывать реальные токены + отдельно рублёвый лимит — смешивает две шкалы.
Рекомендация: кредиты с публично не афишируемым курсом.

---

## 7. Фаза 2 — сжатие (следующий релиз)

1. Проверить, что `CostMicroRub IS NOT NULL` и `CostLimitMicroRub IS NOT NULL` для всех строк
   (после релиза фазы 1 + суток работы):

```sql
SELECT count(*) FROM "LlmUsages" WHERE "CostMicroRub" IS NULL;
SELECT count(*) FROM "SubscriptionPlans" WHERE "CostLimitMicroRub" IS NULL;
```

2. Миграция `LlmCostContract`:
   * `ALTER COLUMN SET NOT NULL` для обеих новых колонок;
   * `DROP COLUMN "TotalTokens"` и `DROP COLUMN "TokensLimit"`;
   * модель коэффициентов — по решению по §5.3.
3. Код: убрать dual-write и legacy-колонки из сущностей; API-поля `totalTokens`/`tokensLimit`
   оставить вычисляемыми (они больше не опираются на БД).
4. Перед выкатом — бэкап: откат образа на версию до фазы 2 после `DROP COLUMN` невозможен.
   Поэтому фаза 2 — только после «отлёжки» фазы 1 и с подтверждённым бэкапом.

---

## 8. Порядок выката

1. **Фаза 1** (миграция A + код + API):
   * задеплоить API — миграция накатится автоматически, старые колонки сохранятся;
   * старый UI работает без изменений (читает deprecated-поля);
   * откат образа безопасен.
2. Добавить в Portainer/`deploy/docker-compose.yml` новые переменные (см. §9), синхронизировать
   расхождение: сейчас в задеплоенном compose есть `Subscriptions__Free__Tokens` и
   `Benchmarks__MaxParallelRuns`, а в репозитории — нет.
3. **Фаза 2**: бэкап → миграция `LlmCostContract` → проверки сумм (см. §10) → через релиз
   удалить deprecated-поля API (или оставить, они дешёвые).
4. **Фаза 3**: коэффициенты моделей → цены за 1M, обновление админки и подписей UI.

---

## 9. Конфигурация и deploy

| Ключ | Значение | Комментарий |
| --- | --- | --- |
| `Subscriptions:Free:CostRub` | `5` | новый; fallback — значение `Free:Tokens`, делённое на 10 000 |
| `Subscriptions:Free:Tokens` | `50000` | deprecated, оставить на переход |
| `Subscriptions:Credits:RubPerCredit` | `0.0001` | курс отображения; числа на экране не меняются |

`deploy/docker-compose.yml` — добавить `Subscriptions__Free__CostRub` и
`Subscriptions__Credits__RubPerCredit` (с `${...}`), `deploy/README.md` — строки в таблицу
переменных. Значения `Subscriptions__Free__*` живут в Portainer, а не в репозитории — обновить
там же.

---

## 10. Тесты и проверка

1. Обновить пин миграции в `Api/Application.Tests/Services/SubscriptionServiceTest.cs`
   на новую (иначе в SQLite не будет новых колонок).
2. Новые тесты:
   * backfill: строка `TotalTokens = 576789` → `CostMicroRub = 57 678 900`;
   * чтение с `NULL` (имитация строки, записанной старым образом) попадает в сумму;
   * сумма/лимит в рублях; `CheckCostLimit` на границе;
   * скидка за неиспользованный лимит не делит на ноль;
   * конвертеры DTO: `totalCost`, `creditsLimit`, deprecated `totalTokens`.
3. Ручная проверка на dev-БД (стек `reportchecker-dev`):
   * суммы до/после миграции совпадают: `sum(CostMicroRub) = sum(TotalTokens) * 100`;
   * `GET /subscriptions/current` отдаёт те же `tokensLimit`, что и до;
   * статистика за 30 дней: график не изменился.
4. Сборка точечно: `dotnet build Api/Api`, `dotnet test Api/Application.Tests`.

---

## 11. Риски

| Риск | Мера |
| --- | --- |
| Откат образа после фазы 1 | новые колонки nullable, dual-write, чтение с fallback |
| SQLite-тесты не переваривают SQL | только `* 100` целочисленно, без `::numeric` и `ALTER TYPE` |
| Старые клиенты (Studio/CLI) в поле | deprecated-поля остаются, изменения только аддитивные |
| Недосчитанные копейки | зафиксировать: точность уже потеряна до 0,0001 ₽/строку, из БД не восстановить |
| Мультивалютность | сейчас только RUB (YooMoney); колонку `Currency` не добавляем, пока нет второй валюты |
| Смена курса кредита | хранится в конфиге, данные не пересчитываются; при смене меняются только подписи |

---

## 12. Открытые вопросы (нужно решение владельца)

1. **Что видит пользователь:** кредиты (рекомендуется) или рубли? Если рубли — раскрывается
   закупочная стоимость и маржа.
2. **Отдавать ли `cost` в пользовательских ответах** (`/statistics/*`, `/subscriptions/current`)
   или только админу, а пользователю — только кредиты?
3. **Срок жизни deprecated-полей** `totalTokens`/`tokensLimit`: до обновления минимальных
   версий Studio/CLI или бессрочно (они вычисляемые и почти бесплатны).
4. **Коэффициенты моделей:** переносить в цены за 1M в фазе 1 (заодно с основной миграцией)
   или отдельной фазой 3?
5. **Маркировка расхода:** `cost_rub` — это наша закупка; нужно ли учитывать наценку
   в лимите (сейчас лимит = закупка)?

---

## 13. Разбивка на сессии

| Сессия | Работа | Готово, когда |
| --- | --- | --- |
| 1 | Хелпер `Money`, миграция A, сущности/конфиги, репозиторий с dual-write и fallback, тесты backfill/сумм | `dotnet test Api/Application.Tests` зелёный, dev-БД мигрирует |
| 2 | `SubscriptionService` (`Limit<decimal>`, скидка, free-config), DTO и контроллеры (аддитивные поля), создание/обновление планов | старые ответы не изменились, новые поля есть в Swagger |
| 3 | Регенерация `Shared/ApiClient` и web `api-client.ts`, подписи «кредиты» в web/Studio (опционально) | UI показывает прежние числа |
| 4 | Фаза 2: проверки, `NOT NULL`, `DROP COLUMN`, бэкап | суммы совпадают, откат не требуется |
| 5 | Фаза 3: коэффициенты → цены за 1M, админка моделей | в API нет «единиц на токен» |

После согласования плана сессии 1–2 можно сделать одним PR: они не меняют поведение
пользователя и не требуют синхронного выката фронтенда.
