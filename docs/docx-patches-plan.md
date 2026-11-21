# План: внесение изменений в DOCX

Статус: согласованный план, реализация в несколько сессий.
Дата: 2026-11-22.

Документ описывает три блока работ в заданном порядке:

1. **Мелкие правки** — то, что нужно починить до основной работы (сессии 1–2).
2. **Применение патчей к DOCX** — API и CLI (сессии 3–6).
3. **«Скачать документ с правками»** — read-only экспорт с ревизиями/примечаниями (сессии 7–8).

## 0. Как работать с планом

- Одна сессия = один пункт из раздела 5; в начале сессии прочитать её целиком и раздел 3–4
  (семантика и защита), в конце — выполнить критерии готовности и отметить сессию в разделе 10.
- Если по ходу выясняется, что решение из раздела 1 нужно менять, — сначала обновить план
  и только потом код, чтобы следующая сессия не работала по устаревшему контракту.
- Каждая сессия заканчивается: сборка затронутых проектов, тесты, обновление README (если
  поведение видно пользователю), коммит и push.
- Сессии 5 и 6 можно менять местами; остальные — по зависимостям из таблицы.

---

## 1. Принятые решения

| Вопрос | Решение |
| --- | --- |
| Единица адресации правки | **Абзац** (`w:p`) = строка главы. Разбиение по run-ам отклонено |
| Как вносится правка | Замена **только изменившегося участка текста** (`w:t`), `w:rPr` исходных run-ов не меняется |
| Формулы, рисунки, поля, закладки | Правка, пересекающаяся с ними, **отклоняется** (патч → `Failed` с понятной причиной) |
| Режим применения (`Применить`) | **Финальный текст** + новая версия (как у LaTeX сегодня) |
| «Скачать документ с правками» | Отдельный read-only экспорт; не создаёт версию, не тратит токены; форматонезависимый через capability провайдера |
| CLI | Применение патчей к docx **входит в scope** (источник `Local` = `WriteMode.External`) |
| VS Code | Только текстовые форматы (LaTeX). К docx не прикасается |
| Studio | Вне scope: LaTeX-редактор. Для `Local`-отчётов docx применение делает CLI |
| PDF | Применение патчей не поддерживаем; review-экспорт — отдельная опциональная сессия |
| Xceed `DocX` | Удалить из зависимостей: не используется, лицензия non-commercial и невалидный пакет на выходе |
| Промпты | Общий промпт + **аддендум по формату** (`{Format}.prompt.txt`) + возможность полного override |
| Структура движка | Отдельный проект `FormatProviders.Docx.Core`, общий для API и CLI |

### Почему не run-адресация (зафиксировано, не пересматриваем)

Замер на реальном Word-документе: 90 абзацев, 188 текстовых run-ов, 43% run-ов короче 10 символов, 41 граница разрывает слово («super»+«script»). Run-адресация даёт обрывки предложений, нестабильную нумерацию (зависит от истории редактирования), ломает структурные операции (добавить/удалить абзац) и всё равно не сохраняет оформление: модель не видит стилей, поэтому при переписывании текст перераспределяется между фрагментами вслепую. Нужный эффект — «не менять стили» — достигается заменой только изменённого участка внутри абзаца.

---

## 2. Архитектура

```
Api/FormatProviders/FormatProviders.Docx.Core/   ← новый проект, только DocumentFormat.OpenXml
  DocxDocumentModel.cs    загрузка пакета, обход блоков, рендер текста, главы
  DocxPatchApplier.cs     Add/Delete/Modify, режимы Final | Revisions
  DocxPatchException.cs   коды причин отказа
        ▲                                   ▲
        │ ProjectReference                  │ ProjectReference
Api/FormatProviders/FormatProviders.Docx/   Shared/FormatProviders/Shared.FormatProviders.Docx/
  DocxFormatProvider : IFormatProvider        DocxFormatProvider : Shared.IFormatProvider
  (API: главы, ApplyPatchAsync)               (CLI: TestSource, PackSources, ApplyPatch)
        ▲
        │
Api/Api → Api/Application → … (capabilities, review-документ, патчи)
```

Почему `Core` лежит внутри `Api/`, а не в `Shared/`: Docker-контекст сборки API — каталог `Api`
(`.github/workflows/main.yml` → `context: Api`, [`Api/Dockerfile`](../Api/Dockerfile)), поэтому
любой проект вне `Api/` не попадёт в образ. CLI будет ссылаться на `Core` из `Api/` — это
нормально: `Core` не зависит ни от Api-абстракций, ни от Shared-моделей, только от OpenXML.

`Core` оперирует собственными входными типами (`DocxPatchLine`, `ApplyMode`), адаптеры
преобразуют в них `ReportChecker.Models.PatchLine` и `ReportChecker.Shared.Models.PatchLine`.
Это позволяет использовать один движок в API и в CLI без общей модели.

---

## 3. Семантика патча для DOCX

Строки главы — 1..N по блокам в порядке документа; заголовки глав в контент не входят (как сейчас).
Контент главы заканчивается переводом строки, поэтому у модели есть «виртуальная» последняя
пустая строка N+1 (сохраняем текущее поведение, чтобы не менять контракт с промптами).

| Операция | Поведение |
| --- | --- |
| `Modify` строка N | Заменить изменившийся участок текста абзаца N; `w:rPr` не трогаем |
| `Delete` строка N | Удалить абзац N (в ячейке таблицы, если он единственный, — очистить текст абзаца) |
| `Add` строка N | Вставить новый абзац после абзаца N |
| `Add` строка 0 | Вставить новый абзац перед первым блоком главы (после её заголовка) |
| `Add` строка N+1 (виртуальная) | Вставить абзац в конец главы |
| `Delete`/`Modify` строка N+1 | Отказ: строки нет |
| `Delete` + `Add` на N | Абзац N удаляется, на его место вставляются новые абзацы в порядке патча |
| `Modify` + `Add` на N | Сначала модификация абзаца N, затем вставка новых абзацев после него |
| Несколько `Modify` на N | Отказ (конфликт) |
| `content` с переводами строк | `Add` → отдельные абзацы; `Modify` → `w:br` внутри абзаца |
| Номер вне диапазона | Отказ (кроме `Add` на N+1 — это «в конец главы») |

Перед операцией `Modify`/`Delete` текст абзаца сверяется с `PatchLine.PreviousContent`
(нормализация: `\r\n`→`\n`, табы и NBSP→пробел, схлопывание пробелов, trim). При несовпадении:

- если в главе ровно один абзац с таким текстом — правим его (устойчивость к сдвигу версии);
- иначе — отказ `TextMismatch`, файл не меняется.

Все отказы внятно логируются и приводят к `PatchStatus.Failed`; молча «применённый» патч без
изменений недопустим.

---

## 4. Защищённые узлы

Правка не должна менять структуру и не редактируемое в Word содержимое. Внутри целевого абзаца
определяются защищённые диапазоны; если изменяемый участок (по результатам diff) с ними
пересекается — отказ `ProtectedContent`.

| Узел | В тексте главы | Правка |
| --- | --- | --- |
| `m:oMath`, `m:oMathPara` | текст формулы включён (для читаемости) | защищён |
| `w:drawing`, `w:pict`, `w:object` | нет | защищён |
| `w:fldSimple`, `w:fldChar` + `w:instrText` | код поля не рендерим; результат поля рендерим | защищён (код не рендерим, результат защищён) |
| Поле TOC (`instrText` содержит `TOC`) | не рендерим полностью | не редактируется |
| `w:bookmarkStart/End`, `w:commentRangeStart/End` | нет | защищён |
| `w:footnoteReference`, `w:endnoteReference` | нет | защищён |
| `w:hyperlink` | текст ссылки | разрешён (правим только отображаемый текст) |
| `w:ins`/`w:del` в абзаце | `w:del` не рендерим | отказ: «в абзаце есть ревизии» |

---

## 5. Сессии

| # | Сессия | Зависит от | Результат |
| --- | --- | --- | --- |
| 1 | Мелкие правки: инфраструктура | — | CLI собирается, убраны блокеры |
| 2 | Мелкие правки: контракт патча и capabilities | 1 | Единая семантика, скрытие «Применить» |
| 3 | Парсер DOCX (текстовая модель) | 1 | Корректный текст глав, таблицы, заголовки |
| 4 | Движок правок + API | 3 | `Применить` работает для docx в API |
| 5 | Промпты по форматам | 4 | Docx-аддендум в промптах |
| 6 | CLI | 4 | CLI применяет патчи к локальному docx |
| 7 | «Скачать документ с правками» (docx) | 4 | Экспорт с ревизиями |
| 8 | Review-экспорт для PDF (опционально) | 7 | Аннотации/приложение |

Сессии 5 и 6 независимы, их можно менять местами. Сессия 7 использует тот же движок в режиме
`Revisions`, поэтому движок пишется с двумя режимами сразу в сессии 4.

---

### Сессия 1 — мелкие правки: инфраструктура

**Цель:** убрать блокеры, чтобы последующие сессии не спотыкались.

Задачи:

1. `Cli/Cli/Cli.csproj:27` — удалить ссылку на несуществующий проект
   `Cli/FormatProviders/Cli.FormatProviders.Latex` (Program использует Shared-провайдер, ссылка
   осталась от старой раскладки). Проверить `dotnet build Cli/Cli`.
2. `.github/workflows/cli.yml` — расширить триггеры: сейчас только `Cli/Cli/Cli.csproj`, нужно
   `Cli/**`, `Shared/**`, `Api/FormatProviders/FormatProviders.Docx.Core/**`.
3. [`Api/FormatProviders/FormatProviders.Docx/FormatProviders.Docx.csproj`](../Api/FormatProviders/FormatProviders.Docx/FormatProviders.Docx.csproj) —
   удалить `PackageReference` `DocX` 5.0.0 (не используется; лицензия non-commercial; после
   `Save()` пакет невалиден и не открывается OpenXML SDK).
4. [`DocxFormatProvider.cs:30`](../Api/FormatProviders/FormatProviders.Docx/DocxFormatProvider.cs#L30) —
   убрать отладочный `Console.WriteLine(level)`.
5. `PatchService` — не позволять провайдеру «тихо» вернуть `null` при неприменённой правке:
   - [`IFormatProvider.ApplyPatchAsync`](../Api/Abstractions/IFormatProvider.cs#L13) возвращает
     `null` в двух случаях: «записано внешним хранилищем» (GitHub, источник не нужен) и «правка
     не применена». Оставить `null` только для первого, второе — исключение.
   - В [`LatexFormatProvider`](../Api/FormatProviders/FormatProviders.Latex/LatexFormatProvider.cs#L155)
     при `patchApplied == false` бросать новое `PatchNotApplicableException` (проект `Exceptions`).
   - [`PatchService`](../Api/Application/Services/PatchService.cs#L75) — логировать причину,
     ставить `Failed` (уже делает `catch`), не ставить `Applied` при исключении.
6. (Опционально, если останется время) Redis-блокировка применения патча по отчёту: сейчас два
   одновременно принятых патча читают один `latestCheck`, второй затирает первый.

Критерии готовности:

- `dotnet build Cli/Cli` проходит; `dotnet build Api/Api` проходит;
- тесты `dotnet test Api/Application.Tests` зелёные;
- поведение LaTeX-патчей не изменилось (кроме честного `Failed` вместо ложного `Applied`).

---

### Сессия 2 — мелкие правки: контракт патча и capabilities

**Цель:** единая семантика `Add/Delete/Modify` и признак «формат поддерживает правки» для UI.

Задачи:

1. **Единая семантика построчного патча.** Сейчас `Add` с `Number = 0` («в начало», как написано
   в [FindIssues.prompt.txt](../Api/AiAgent/Prompts/FindIssues.prompt.txt)) не реализован ни в
   [`LatexFormatProvider`](../Api/FormatProviders/FormatProviders.Latex/LatexFormatProvider.cs#L225),
   ни в [`BenchmarkFixComparer`](../Api/Application/Services/BenchmarkFixComparer.cs). Вынести
   алгоритм в `Api/Models/PatchLineApplier.cs` (чистая функция над списком строк):
   `Apply(IReadOnlyList<string> lines, IReadOnlyList<PatchLine> patch) -> IReadOnlyList<string>`,
   с семантикой из раздела 3 (в части построчных правил), включая `Add` с `Number = 0`.
   Перевести на него LaTeX-провайдер и `BenchmarkFixComparer`; покрыть таблицей тестов
   (`Add(0)`, `Add` в середину/конец, `Delete`, `Modify`, комбинации, выход за диапазон).
   Важно: сохранить текущее поведение LaTeX, чтобы не менять результат существующих патчей —
   при `Modify` + `Delete` на одной строке побеждает `Modify`; `Delete` + `Add` на одной строке
   означает замену строки добавляемыми. Исправление `Add(0)` — намеренное изменение поведения
   (сейчас такие строки теряются молча).
2. **Capabilities.** Добавить в `IFormatProvider`:
   ```csharp
   public bool SupportsPatch => false;
   ```
   и переопределить `true` у LaTeX (docx — в сессии 4). В `ReportDto` добавить `PatchSupported`
   ([ReportDto.cs](../Api/Api/Dtos/ReportDto.cs), [ReportConverter.cs](../Api/Api/Converters/ReportConverter.cs));
   провайдер берётся через `IProviderService.GetFormatProviderOrDefault(report.Format)`.
3. **UI.** В [patch.html](../ReportChecker/src/app/components/patch/patch.html#L21) не показывать
   «Применить»/«Отказаться», если `patchSupported == false`; вместо этого — neutral-уведомление
   «Внесение правок для этого формата недоступно» (PDF до появления поддержки).
4. **Регенерация NSwag-клиентов** (web + CLI) после изменения DTO:
   [ReportChecker/nswag.json](../ReportChecker/nswag.json), [Cli/Services/nswag.json](../Cli/Services/nswag.json).
   Практика: API-конфиг web смотрит на `api.reportchecker.ru`, CLI — на `localhost:5000`; регенерация
   выполняется против задеплоенного API (или локально поднятого с доступными зависимостями).
5. **Документация.** В [README](../README.md) в таблице «Форматы» поправить колонку «Патчи» для
   PDF/DOCX («—» с пояснением), в «Известные ограничения» — актуальная формулировка.

Критерии готовности:

- тесты на `PatchLineApplier` покрывают все комбинации; LaTeX и бенчмарк используют один код;
- PDF не показывает кнопку «Применить»; LaTeX показывает и работает как раньше;
- клиенты web/CLI пересобраны, `npm run build` (web) и `dotnet build Cli/Cli` зелёные.

---

### Сессия 3 — парсер DOCX (текстовая модель)

**Цель:** один обход документа, пригодный и для чтения глав, и для применения патчей.

Создать проект `Api/FormatProviders/FormatProviders.Docx.Core` (net10.0, только
`DocumentFormat.OpenXml`, `DiffPlex` при необходимости) и перенести в него разбор:

1. `DocxDocumentModel.Load(byte[] bytes)`:
   - копирование во **expandable** `MemoryStream` (`new MemoryStream(byte[])` не расширяется —
     при `Dispose` падает `Memory stream is not expandable`);
   - обход блоков: абзацы body, абзацы в `w:tbl` (в порядке документа), содержимое `w:sdtContent`;
     колонтитулы, сноски, `w:txbxContent` — вне scope;
   - рендер текста: `w:t` (с `xml:space`), `w:tab` → `\t`, `w:br`/`w:cr` → пробел; `w:instrText`
     не рендерим; `w:delText`/`w:del` не рендерим; `m:t` рендерим и помечаем как защищённый
     диапазон; результат поля рендерим, код — нет; поле TOC пропускаем целиком;
   - для каждого блока: `Line`, `Text`, `ProtectedRanges`, `HasRevisions`, `IsInTable`,
     `IsOnlyBlockInCell`, ссылка на элемента XML;
   - заголовки: `w:pStyle` → цепочка `w:basedOn` → `w:outlineLvl` стиля; затем `w:outlineLvl`
     самого абзаца; фолбэк по имени стиля (`heading N`, `заголовок N`). Уровни 0..3 — главы
     (исправить несогласованность текущего кода: стили уровня 3 сейчас игнорируются);
     заголовки в таблицах главами не считаем;
   - `Chapters`: путь из заголовков + блоки + `Content` (строки через `\n` + завершающий `\n`,
     как сейчас).
2. [`DocxFormatProvider.GetChaptersAsync`](../Api/FormatProviders/FormatProviders.Docx/DocxFormatProvider.cs#L19)
   переписать на `DocxDocumentModel`; `ChapterSeparator` остаётся конфигом.
3. `TestSourceAsync` — учитывать `archive.EntryFilePath ?? archive.Name` (docx внутри zip), сейчас
   проверяется только имя архива.
4. Версионировать кэш глав в Redis: ключ `chapters-{checkId}` → `chapters-v2-{checkId}`
   ([CheckService](../Api/Application/Services/CheckService.cs)), иначе после смены рендера до часа
   используются старые главы. Отметить в релиз-нотах, что нумерация строк docx могла измениться.

Критерии готовности:

- текст глав не содержит кодов полей, удалённых ревизий и `instrText`;
- таблицы видны в контенте, формулы — в виде текста и помечены защищёнными;
- заголовки определяются по basedOn/outlineLvl/имени стиля; уровни 0..3;
- старые docx-отчёты проверяются без ошибок; тесты на рендер и структуру добавлены.

---

### Сессия 4 — движок правок + API

**Цель:** «Применить» для docx: финальный текст и новая версия (как LaTeX).

1. `DocxPatchApplier` в Core:
   - вход: `DocxChapter`, набор `DocxPatchLine`, `ApplyMode.Final | Revisions`;
   - `Modify`: diff «старый текст абзаца → новый» (DiffPlex по символам или собственный
     LCS/префикс-суффикс), удаление/вставка только затронутых символов в `w:t`; новые символы
     вставляются в `w:t` точки вставки (rPr сохраняется); если точка вставки между run-ами —
     новый `w:r` с клонированным `rPr`; пустые «осиротевшие» run-ы без содержания удаляются;
   - `Add`: новый `w:p` с клонированием `pPr` (стиль, `numPr`) у опорного абзаца и `rPr` первого
     текстового run-а; `\n` в `content` → отдельные абзацы;
   - `Delete`: удаление `w:p`; в ячейке таблицы — очистка текста, если абзац единственный;
   - защита из раздела 4; проверка `PreviousContent`; отказы — `DocxPatchException` с кодом;
   - `Revisions`: те же hunks, обёрнутые в `w:ins`/`w:del` (+ `w:pPr/w:rPr/w:ins|del` для метки
     абзаца), уникальные `w:id` больше максимального в документе, автор/дата;
   - пост-валидация `OpenXmlValidator(FileFormatVersions.Office2019)`: сравниваем набор ошибок
     с ошибками исходника, новые ошибки → отказ, файл не пишем;
   - сохранение: `Document.Save()`, затем **после** dispose пакета `ms.ToArray()` (иначе данные
     не сбрасываются в поток).
2. Провайдер API:
   - `DocxFormatProvider.ApplyPatchAsync`: чтение потока архива → модель → поиск главы по имени →
     применение → запись: `archive.EntryFilePath is { } entry ? WriteAsync(entry, …) : WriteAsync(…)`;
   - `SupportsPatch => true`;
   - реализовать `SingleFileArchive.WriteAsync` для File-источника
     ([SingleFileArchive.cs](../Api/SourceProviders/SourceProviders.File/SingleFileArchive.cs),
     [FileSourceProvider.cs:47](../Api/SourceProviders/SourceProviders.File/FileSourceProvider.cs#L47)):
     новая запись `FileCheckSource` + загрузка в S3 (по образцу
     [YandexDiskFileArchive](../Api/SourceProviders/SourceProviders.YandexDisk/YandexDiskArchives.cs#L36)).
3. Инфраструктура: добавить Core в [ReportChecker.slnx](../ReportChecker.slnx) и в
   [`Api/Dockerfile`](../Api/Dockerfile) (`COPY ["FormatProviders/FormatProviders.Docx.Core/...", ...]`).
4. Тесты (см. раздел 6) на движок и на `PatchService` с фейковым архивом (`WriteMode.Internal`).

Критерии готовности:

- docx-патч из веба применяется: новая версия, файл скачивается и открывается в Word;
- формулы/рисунки/поля не пострадали; правки, задевающие их, дают `Failed` с причиной;
- файл без патча (невалидный исходник) не становится хуже: новых ошибок валидатора нет;
- zip-источник с docx внутри применяет патч по `EntryFilePath`, остальные файлы архива целы.

---

### Сессия 5 — промпты по форматам

**Цель:** модель знает особенности формата; правки становятся минимальными.

1. Передавать формат в агент: `AiAgent` получает `format`; в
   [`AiAgentFactory.CreateClientAsync(Report, …)`](../Api/AiAgent/AiAgentFactory.cs#L18) —
   `report.Format`; в перегрузках — новый необязательный параметр `format`; бенчмарк передаёт
   `case.Format` (проброс через `IBenchmarkAiService.FindIssuesAsync`).
2. [`GetSystemPrompt`](../Api/AiAgent/AiAgent.cs#L69): порядок поиска `{Agent}.{Format}.prompt.txt`
   → `{Format}.prompt.txt` → `{Agent}.prompt.txt`; кэш загруженных строк; ошибка, если не найдено
   ничего. Файлы включены в embedded resources
   ([csproj](../Api/AiAgent/AiAgent.csproj#L12)), просто добавить новые.
3. `Prompts/Docx.prompt.txt` — аддендум (черновик в Приложении A). `Prompts/Latex.prompt.txt`
   и `Prompts/Pdf.prompt.txt` — по мере необходимости; generic-промпты не дублируем.
4. Тесты: fallback (нет аддендума → общий), аддендум подмешивается, бенчмарк получает формат.

Критерии готовности:

- docx-промпт виден в запросах (лог/тест), правки от модели не переписывают строку целиком;
- существующие LaTeX-отчёты и бенчмарки работают без изменений промптов.

---

### Сессия 6 — CLI

**Цель:** для источника `Local` (сервер не пишет: `WriteMode.External`) патчи к docx применяет CLI.

1. Новый проект `Shared/FormatProviders/Shared.FormatProviders.Docx`:
   - `Key = "Docx"`, `TestSourceAsync` — расширение `.docx` (без учёта регистра);
   - `PackSourcesAsync` — одиночный файл: `SourcePack(Key, stream, fileName, fileName)`;
   - `GetUpdateTimeAsync` — `File.GetLastWriteTimeUtc`;
   - `ApplyPatchAsync` — чтение файла → Core (`ApplyMode.Final`) → атомарная запись
     (временный файл + `File.Move(overwrite: true)`);
   - остальные члены интерфейса (`FilePositionByChapterPosition`, `IssuesToFileIssuesAsync`,
     `PatchToFilePatchAsync`) — `NotSupportedException` (CLI их не вызывает).
2. [`Cli/Cli/Cli.csproj`](../Cli/Cli/Cli.csproj) — ProjectReference на новый проект;
   [`Program.cs`](../Cli/Cli/Program.cs#L34) — регистрация обоих провайдеров
   (`IEnumerable<IFormatProvider>` уже используется в `ReportService`).
3. Обработка ошибок: `DocxPatchException` → сообщение с причиной + `PatchStatus.Failed`;
   `IOException` (файл открыт в Word) → не менять статус, повторить на следующем цикле.
4. Версия CLI (`<Version>` в [Cli.csproj](../Cli/Cli/Cli.csproj)) — поднять при выпуске (1.2.0).
5. Добавить новый проект в [ReportChecker.slnx](../ReportChecker.slnx) (папка `/Shared/FormatProviders/`).
6. Проверить сценарий целиком: локальный docx → отчёт `Local` → правка принята в вебе →
   CLI применил к файлу → статус `Applied`, файл открывается в Word.

Критерии готовности:

- CLI собирается и применяет патчи к docx и к LaTeX;
- при устаревшем патче файл не портится, статус `Failed`, в консоли понятная причина;
- VS Code и Studio не затронуты.

---

### Сессия 7 — «Скачать документ с правками» (docx)

**Цель:** отдельный read-only экспорт: документ с ревизиями ИИ, без новой версии и без расхода
токенов. Форматонезависимо, включается только там, где формат это умеет.

1. Модели: `ReviewDocumentKind { None, Revisions, Annotations }`, `ReviewMark`
   (глава, строка, заголовок, текст замечания, `PatchLine[]?`), `ReviewDocument`
   (имя файла, mime, поток).
2. `IFormatProvider`:
   ```csharp
   public ReviewDocumentKind ReviewKind => ReviewDocumentKind.None;
   public Task<ReviewDocument?> BuildReviewDocumentAsync(IFileArchive archive,
       IReadOnlyCollection<ReviewMark> marks, CancellationToken ct = default) => Task.FromResult<ReviewDocument?>(null);
   ```
   `DocxFormatProvider.ReviewKind = Revisions`.
3. Сервис `IReviewDocumentService` (Application): отчёт → последняя проверка → открытые issues
   отчёта (`Status = Open`; `Issue` — сущность уровня отчёта, `GetAllIssuesOfReportAsync`) →
   marks из патчей со статусом `Completed` (применённые и отклонённые не включаем, иначе ревизии
   продублируют текст); правки, не нашедшие свою строку в последней версии, пропускаются и
   считаются; доступ `Read` через `IReportAccessService`.
4. Эндпоинт `GET /api/v1/reports/{reportId}/review-document` → `FileStreamResult` с
   `Content-Disposition` (RFC 5987), `Cache-Control: no-store`; при `ReviewKind == None` — 400/404
   с пояснением. Если часть правок разместить не удалось — заголовок `X-Review-Skipped: N`
   и запись в лог (в UI — уведомление).
5. Docx-экспортёр: движок в режиме `Revisions` (сессия 4), автор `ReportChecker`, дата = `CreatedAt`
   патча, уникальные `w:id`; Word-комментарии с заголовком/текстом замечания — если успеваем,
   иначе отдельной задачей (HTML из комментариев конвертировать в plain text).
6. DTO/UI: `ReviewKind` в `ReportDto`, кнопка «Скачать документ с правками» в шапке отчёта
   ([report.page.html](../ReportChecker/src/app/pages/report.page/report.page.html)) по условию
   `reviewKind === 'Revisions'`; регенерация NSwag-клиентов.
7. Тесты: выходной docx проходит валидатор; «принять все ревизии» даёт ожидаемый текст; версия
   не создаётся (число проверок не изменилось); доступ постороннему запрещён.

Критерии готовности:

- кнопка видна для docx и не видна для PDF/LaTeX (до сессии 8);
- скачанный файл открывается в Word, ревизии подписаны и принимаются/отклоняются;
- экспорт не создаёт версий, не пишет в S3 и не тратит токены.

---

### Сессия 8 (опционально) — review-экспорт для PDF/LaTeX

- PDF: `ReviewKind = Annotations`. Спайк: настоящие аннотации требуют координат — их можно
  восстановить поиском текста строки по словам PdfPig; запись аннотаций — библиотека с
  приемлемой лицензией (PdfPig только читает, iText7 — AGPL, PDFsharp 6 — MIT, низкоуровневый
  API). Быстрый fallback — «PDF + приложение со списком замечаний».
- LaTeX: `Revisions` в виде `.tex` с `\todo`/diff-файлом — по запросу.

---

## 6. Сквозные требования

### Тесты

Генерировать docx-фикстуры кодом (OpenXML) в тестовом хелпере, без бинарных блобов в репозитории;
для проверки реальной вёрстки — 1–2 маленьких файла, сделанных в Word, если появятся.

Обязательные кейсы:

1. `Modify` опечатки в обычном run — текст изменён, `rPr` не тронут.
2. `Modify` внутри bold-run — bold сохранён.
3. `Modify` через границу стилей — неизменённые run-ы целы, у вставки стиль точки вставки.
4. `Modify` в абзаце с формулой вне изменяемого участка — разрешено, формула цела.
5. `Modify`, задевающий формулу/поле/рисунок — отказ `ProtectedContent`.
6. `Modify` в абзаце с ревизиями — отказ.
7. `Delete` абзаца; `Delete` единственного абзаца ячейки таблицы (текст очищен, таблица валидна).
8. `Add` в начало (0), в середину, в конец (N и N+1), с `numPr`.
9. `content` с `\n`: `Add` → несколько абзацев, `Modify` → `w:br`.
10. `PreviousContent` не совпал — отказ, файл не изменён.
11. `PreviousContent` не совпал, но в главе ровно один такой абзац — применено к нему.
12. Повторное применение того же патча — отказ (идемпотентность).
13. Глава не найдена — отказ (в API → `Failed`).
14. zip-источник: правка по `EntryFilePath`, остальные файлы архива целы.
15. Режим `Revisions`: «принять все» = ожидаемый текст, валидатор зелёный, `w:id` уникальны.
16. Валидатор: исходник с известными ошибками — новых не добавляется.
17. Производительность: глава 200 абзацев, патч 50 строк — < 200 мс.

### CI, Docker, клиенты

- [`Api/Dockerfile`](../Api/Dockerfile) — `COPY` для `FormatProviders.Docx.Core.csproj`.
- [`.github/workflows/cli.yml`](../.github/workflows/cli.yml) — расширить `paths`, версия CLI.
- [`.github/workflows/main.yml`](../.github/workflows/main.yml) — `Api/**` уже покрывает Core;
  опционально добавить шаг `dotnet test Api/Application.Tests` (сейчас тесты в CI не гоняются).
- NSwag: любое изменение DTO/эндпоинтов → регенерация web и CLI клиентов, в том же коммите.

### Документация

README: таблица форматов (DOCX — патчи и review-экспорт), «Известные ограничения», обзор API
(новый эндпоинт), при необходимости — конфиг. Ссылка на этот план — в разделе про патчи.

---

## 7. Риски и меры

| Риск | Мера |
| --- | --- |
| Word не открывает пропатченный файл (валидатор ≠ Word) | консервативные правки, валидатор, сохранение предыдущей версии в S3; ручная проверка в Word перед релизом |
| Смена рендера сдвигает нумерацию строк docx | версия ключа кэша глав, проверка `PreviousContent`, релиз-нота |
| Устаревший патч правит не тот абзац | верификация `PreviousContent` + уникальный поиск по тексту, иначе `Failed` |
| Документы с ревизиями/защитой/полями | явные отказы с понятной причиной, не портить файл |
| Конкурирующие применения патчей | Redis-блокировка по отчёту (сессия 1, опционально) |
| Слишком большие файлы | лимит размера на применение и на review-экспорт (лог + ошибка) |
| CLI: файл открыт в Word | `IOException` → повтор на следующем цикле, статус не меняется |
| GitHub-источник: коммит бинарника | существующий механизм `UpdateFile`, учесть лимит Contents API |

## 8. Вне scope

- run-адресация патчей, стилевая разметка в промпте;
- `.doc`, `.docm`, документы с цифровой подписью/защитой;
- колонтитулы, сноски, текстовые поля (`w:txbxContent`) в текстовой модели;
- VS Code и Studio — поддержка docx;
- применение патчей к PDF;
- применение нескольких патчей одной версией («Применить все»), применение без новой версии.

## 9. Открытые вопросы

1. Word-комментарии с текстом замечаний в review-экспорте — обязательны или достаточно ревизий?
2. PDF review-экспорт: настоящие аннотации или «приложение со списком» на первом шаге?
3. Нужен ли в review-экспорте фильтр «только выбранные замечания» (по `issueIds`)?
4. Батч-применение патчей — оставляем на будущее или планируем сразу после сессии 7?

---

## 10. Прогресс

Отмечать по завершении сессии, с хешем коммита.

- [ ] Сессия 1 — мелкие правки: инфраструктура
- [ ] Сессия 2 — мелкие правки: контракт патча и capabilities
- [ ] Сессия 3 — парсер DOCX (текстовая модель)
- [ ] Сессия 4 — движок правок + API
- [ ] Сессия 5 — промпты по форматам
- [ ] Сессия 6 — CLI
- [ ] Сессия 7 — «Скачать документ с правками» (docx)
- [ ] Сессия 8 (опционально) — review-экспорт для PDF/LaTeX

---

## Приложение A. Черновик аддендума промпта для Docx

Файл `Api/AiAgent/Prompts/Docx.prompt.txt`:

```
Документ имеет формат Microsoft Word (DOCX).
Строка — это абзац документа. Внутри абзаца текст может быть разбит на несколько
фрагментов с разным оформлением (курсив, полужирный, гиперссылки); при внесении
правки оформление не меняется.
Правь минимально: изменяй только ошибочный фрагмент и оставляй остальной текст
строки дословно. Если переписать строку целиком, оформление может потеряться.
В строке могут быть формулы, рисунки и поля (например, ссылки на рисунки) —
их содержимое защищено: не предлагай патч, если для исправления нужно изменить
формулу, рисунок или поле.
Поле patch:
- `Add` — добавить новый абзац после указанной строки; `number: 0` — в начало главы;
- `Modify` — заменить текст абзаца;
- `Delete` — удалить абзац.
Не добавляй в `content` служебные символы (переносы строк, маркеры списков) и не
трогай заголовки, которых нет в переданном тексте.
```

## Приложение B. Текущее состояние (что именно сломано)

| Место | Проблема |
| --- | --- |
| [`Cli/Cli/Cli.csproj:27`](../Cli/Cli/Cli.csproj#L27) | ссылка на несуществующий `Cli.FormatProviders.Latex` → CLI не собирается |
| [`SingleFileArchive.cs:8`](../Api/SourceProviders/SourceProviders.File/SingleFileArchive.cs#L8) | `WriteMode.Internal` без `WriteAsync` → одиночный docx нельзя сохранить |
| [`DocxFormatProvider.cs`](../Api/FormatProviders/FormatProviders.Docx/DocxFormatProvider.cs) | `InnerText` тянет коды полей/удалённые ревизии/формулы; нет `ApplyPatchAsync`; отладочный вывод; заголовки только по `outlineLvl` стиля |
| [`PatchService.cs:75-78`](../Api/Application/Services/PatchService.cs#L75) | провайдер вернул `null` → статус всё равно `Applied` |
| [`LatexFormatProvider.cs:225`](../Api/FormatProviders/FormatProviders.Latex/LatexFormatProvider.cs#L225) | `Add` с `Number = 0` не реализован (как и в `BenchmarkFixComparer`) |
| [patch.html:21](../ReportChecker/src/app/components/patch/patch.html#L21) | «Применить» показывается для форматов без поддержки (PDF) |
| [FormatProviders.Docx.csproj](../Api/FormatProviders/FormatProviders.Docx/FormatProviders.Docx.csproj) | неиспользуемый Xceed `DocX` 5.0.0 (non-commercial, невалидный вывод) |
| [cli.yml](../.github/workflows/cli.yml) | триггер только по `Cli/Cli/Cli.csproj` |

## Приложение C. Ручной чек-лист приёмки

1. Веб, docx из файла: проверка → «Применить» → новая версия → скачать → открыть в Word.
2. Веб, docx с формулами: патч на строку без формулы применяется; патч, задевающий формулу, — `Failed`
   с понятной причиной.
3. Веб, PDF: кнопки «Применить» нет.
4. CLI, локальный docx: правка принята в вебе → файл изменён, статус `Applied`, Word открывает.
5. CLI, файл закрыт с ошибкой: патч не применился, статус `Failed`, файл не испорчен.
6. Review-экспорт docx: скачать, открыть в Word, принять/отклонить ревизии, сравнить с исходником.
7. Регрессия LaTeX: патч применяется как раньше; review-кнопки нет.
8. Бенчмарк: прогон LaTeX-теста проходит, как раньше.
