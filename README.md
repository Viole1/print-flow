## Структура решения

```text
src/
  PrintFlow.Domain/          # Сущности, состояния, бизнес-правила (без зависимостей на EF/HTTP)
  PrintFlow.Application/     # Сценарии, DTO, общие исключения/коды ошибок
  PrintFlow.Infrastructure/  # EF Core DbContext, Identity-хранилища, сидинг
  PrintFlow.Api/             # ASP.NET Core Web API, middleware, composition root
  PrintFlow.Web/             # Blazor Web App (Interactive Server), обращается к API по HTTP
tests/
  PrintFlow.Domain.Tests/       # Unit-тесты домена (конфигурация, расчёт, скидки, состояния)
  PrintFlow.Application.Tests/  # Дерево документа (Composite/Visitor) и Memento редактора конфигурации
  PrintFlow.IntegrationTests/   # Сквозные тесты API на реальном PostgreSQL (Testcontainers, нужен Docker)
```

Зависимости между слоями: `Application → Domain`; `Infrastructure → Application, Domain`;
`Api → Application, Infrastructure`. `Web` не ссылается на внутренние слои напрямую и работает
через HTTP: `ApiClient` (`PrintFlow.Web/Services`) — scoped-сервис на каждую Blazor-цепочку со
своим `CookieContainer`, поэтому cookie Identity хранится на стороне сервера Web для каждой
браузерной сессии.

## Запуск через Docker Compose

```powershell
docker compose up --build
```

- PostgreSQL: `localhost:5432` (db/user/password: `printflow`).
- API: `http://localhost:8080` (миграции и сидинг роли/оператора выполняются автоматически при старте).
- Web: `http://localhost:8081`.

Начальный оператор (создаётся сидингом, см. FR-01): `operator@printflow.local` / `Operator#12345`
(переопределяется переменными `Seed__Operator__Email` / `Seed__Operator__Password`).

## Локальный запуск без Docker

1. Поднять PostgreSQL локально (см. `docker-compose.yml` для параметров) или `docker compose up postgres`.
2. `dotnet ef database update --project src/PrintFlow.Infrastructure --startup-project src/PrintFlow.Api`
   (либо просто запустить API — миграции применяются автоматически при старте).
3. `dotnet run --project src/PrintFlow.Api` (порт см. `src/PrintFlow.Api/Properties/launchSettings.json`).
4. `dotnet run --project src/PrintFlow.Web`.

## Тесты

```powershell
dotnet test tests/PrintFlow.Domain.Tests/PrintFlow.Domain.Tests.csproj        # 90 unit-тестов
dotnet test tests/PrintFlow.Application.Tests/PrintFlow.Application.Tests.csproj # 12 тестов (Composite/Visitor/Memento)
dotnet test tests/PrintFlow.IntegrationTests/PrintFlow.IntegrationTests.csproj # 14 сквозных тестов, нужен Docker
```

Интеграционные тесты сами поднимают контейнер `postgres:16-alpine` (Testcontainers), применяют
миграции и сидинг и работают с API через `WebApplicationFactory<Program>`; каждая проверка
использует собственную cookie-сессию. Они покрывают обязательные проверки раздела 11
спецификации: сквозной сценарий (конфигурация → котировка → отправка → возврат → новый макет →
принятие → производство → готовность → завершение → документ), идемпотентность `submit`,
устаревшую котировку, заказ без позиций/макетов, конкурентные изменения одной версии, запрет
чужих заказов/файлов и операторских эндпоинтов, повтор заказа, запрещённые переходы, неизменность
согласованной цены и документа после изменения каталога.

## Карта паттернов GoF → классы → сценарий → тест

Заполняется по мере реализации последующих этапов (см. раздел 12 спецификации).
Статус: ✅ реализован, ♻️ переиспользован на последующем этапе (без нового кода паттерна), ⬜ не реализован.

| № | Паттерн | Статус | Классы | Сценарий | Тест |
|---|---------|--------|--------|----------|------|
| 1 | Builder | ✅♻️ | `PrintItemConfigurationBuilder` (`PrintFlow.Domain/Configuration`) | Сборка `PrintItemConfiguration` из варианта каталога + количества + сгибов + услуг; `Build()` проверяет полноту и прогоняет цепочку проверок (паттерн №8, раздел 4). Этап 4 переиспользует билдер при добавлении/изменении позиции черновика (`OrderAppService`, через `ConfigurationAppService`) | `tests/PrintFlow.Domain.Tests/Configuration/PrintItemConfigurationBuilderTests.cs` |
| 2 | Factory Method | ✅ | `DocumentExportService`, `HtmlDocumentExportService`, `PdfDocumentExportService` (`PrintFlow.Application/Documents`) | Общий процесс экспорта (`ExportAsync`: построить модель → получить рендерер → отрендерить), переопределяемый `CreateRenderer()` выбирает HTML-рендерер (создаётся напрямую) или PDF-рендерер (внедряется DI как `IDocumentRenderer`, см. Adapter №5) | `OrderLifecycleTests.FullScenario_Configuration_To_Completed_With_Document` (HTML/PDF), `CatalogChange_DoesNotAffectSubmittedOrderPriceOrDocument` |
| 3 | Prototype | ✅ | `Order.CreateRepeatDraft`, `OrderItem.CloneForRepeat` (`PrintFlow.Domain/Orders/OrderEntities.cs`); `RepeatOrderCommand` (`PrintFlow.Application/Orders/Commands`) | Копирование конфигураций позиций (вариант/количество/сгибы/услуги) в новый `Draft` с новыми идентификаторами; явно исключены цены, снимки, макеты и история. Конфликт `ACTIVE_DRAFT_EXISTS`, если активный черновик уже есть | `tests/PrintFlow.Domain.Tests/Orders/OrderTests.cs` (`OrderRepeatTests`) |
| 4 | Decorator | ✅♻️ | `ServiceChargeDecorator`, `LaminationCharge`, `RoundedCornersCharge`, `PackagingCharge`, `ItemPriceCalculatorFactory` (`PrintFlow.Domain/Pricing`) | Оборачивание базового расчёта позиции цепочкой услуг в фиксированном порядке (ламинация → скругление → упаковка), независимо от порядка выбора. Этап 4 переиспользует для отображаемой цены позиции черновика | `tests/PrintFlow.Domain.Tests/Pricing/ItemPriceCalculatorTests.cs` |
| 5 | Adapter | ✅ | `DocumentRendererAdapter`, `QuestPdfOrderDocument` (`PrintFlow.Infrastructure/Documents`) | Адаптирует fluent/`IDocument`-API библиотеки QuestPDF к собственному `IDocumentRenderer.RenderAsync`, так что остальная система не знает о конкретной PDF-библиотеке | `OrderLifecycleTests.FullScenario_Configuration_To_Completed_With_Document` (`GET .../documents/pdf` возвращает поток `%PDF-`) |
| 6 | Facade | ✅ | `CheckoutFacade` (`PrintFlow.Application/Orders`) | Координирует проверку состояния/версии черновика, пересчёт актуального расчёта (переиспользуя Builder/Template Method/Decorator/Strategy), создание/проверку котировки (`Quote`), фиксацию снимков позиций и отправку/отмену заказа за тремя простыми методами (`CreateQuoteAsync`/`SubmitAsync`/`CancelAsync`) | `tests/PrintFlow.IntegrationTests/OrderLifecycleTests.cs` (`Submit_WithSameKey_ReplaysWithoutSecondTransition`, `ChangedDraft_InvalidatesOldQuote`, `Submit_WithoutArtwork_IsRejected`, `EmptyOrder_CannotBeQuoted`); доменные guard'ы — `tests/PrintFlow.Domain.Tests/Orders/OrderTests.cs` и `QuoteTests` |
| 7 | Strategy | ✅♻️ | `IDiscountStrategy`, `VolumeDiscountStrategy`, `PromoCodeDiscountStrategy`, `DiscountSelector` (`PrintFlow.Domain/Pricing`) | Выбор наиболее выгодной допустимой скидки (объём/промокод), скидки не складываются, при равенстве выигрывает скидка за объём. Этап 4 переиспользует для пересчёта скидки черновика (`OrderAppService.RecalculateAsync`), этап 5 — для повторного расчёта при котировке/отправке (`BuildPriceBreakdownAsync`) | `tests/PrintFlow.Domain.Tests/Pricing/DiscountStrategyTests.cs` |
| 8 | Chain of Responsibility | ✅ | `PrintItemValidationHandler`, `ParametersHandler`, `CompatibilityHandler`, `QuantityHandler`, `UrgencyHandler`, `ArtworkHandler`, `PrintItemValidationChain` (`PrintFlow.Domain/Configuration/PrintItemValidationChain.cs`) | Цепочка «параметры → совместимость → тираж → срочность → макеты»: каждый обработчик делает одну проверку и передаёт контекст дальше, первый непройденный обрывает цепочку исключением. `Build()` запускает цепочку: при предварительном расчёте обработчик макетов пропускается; срочность проверяется при `PATCH /orders/{id}`, при добавлении/изменении позиций срочного заказа и при котировке/отправке; макеты — при отправке (`SubmitOrderCommand`) | `tests/PrintFlow.Domain.Tests/Configuration/PrintItemValidationChainTests.cs`; интеграционный `Urgency_IsRejected_ForTexturedMaterialAndLargeRuns`, `Submit_WithoutArtwork_IsRejected` |
| 9 | State | ✅ | `OrderState` и подклассы `DraftState`/`SubmittedState`/`RequiresChangesState`/`AcceptedState`/`InProductionState`/`ReadyState`/`CompletedState`/`CancelledState`, `OrderStateFactory` (`PrintFlow.Domain/Orders/States`) | `Order` хранит `Status` (enum, колонка БД) как раньше, но все guard-методы (`EnsureEditable`, `EnsureCancellable`, `EnsureAcceptable`, `EnsureRequestChangesAllowed`, `EnsureStartProductionAllowed`, `EnsureMarkReadyAllowed`, `EnsureCompleteAllowed`, `EnsureResubmittable`) делегируют вопрос «что можно из этого состояния» stateless-синглтону состояния вместо `switch` по enum | `tests/PrintFlow.Domain.Tests/Orders/OrderTests.cs` (guard-тесты по каждому статусу) |
| 10 | Command | ✅ | `IOrderCommand` и `SubmitOrderCommand`/`ResubmitOrderCommand`/`CancelOrderCommand`/`AcceptOrderCommand`/`RequestChangesOrderCommand`/`StartProductionOrderCommand`/`MarkReadyOrderCommand`/`CompleteOrderCommand` (`PrintFlow.Application/Orders/Commands`) | Каждое действие клиента/оператора — исполняемый объект с единственным `ExecuteAsync()`, конструируемый и выполняемый `CheckoutFacade`/`OperatorOrderAppService` под общим `IdempotencyGuard`; отмена выполнения не требуется (спец. раздел 6) | `OrderLifecycleTests.FullScenario_Configuration_To_Completed_With_Document`, `Cancel_AfterAccepted_IsRejected`; доменные guard'ы — `tests/PrintFlow.Domain.Tests/Orders/OrderTests.cs` |
| 11 | Observer | ✅ | `IOrderObserver`, `OrderHistoryObserver`, `OrderNotificationObserver`, `OrderObservers.AttachDefault` (`PrintFlow.Application/Orders`); `Order.Subscribe`/`Notify` (Subject, `PrintFlow.Domain/Orders`) | `Order` синхронно уведомляет подписчиков при каждом переходе статуса; подписчики пишут `order_history` и `notifications` в той же `SaveChangesAsync`, что и сам переход (атомарность, NFR-03) | `tests/PrintFlow.Domain.Tests/Orders/OrderTests.cs` (`Subscribe_NotifiesObserverOnStatusChange`, `Subscribe_PropagatesCommentForRequestChanges`) |
| 12 | Template Method | ✅♻️ | `ProductPriceCalculatorBase`, `BusinessCardPriceCalculator`, `PosterPriceCalculator`, `BookletPriceCalculator` (`PrintFlow.Domain/Pricing`) | Общий алгоритм `ItemBase = SetupFee + Quantity × UnitPrintPrice`; буклет переопределяет описание строки печати, добавляя число сгибов. Этапы 4–5 переиспользуют для цены позиции черновика и для котировки/отправки | `tests/PrintFlow.Domain.Tests/Pricing/ItemPriceCalculatorTests.cs` |
| 13 | Memento | ✅ | `ItemConfigurationEditor` (Originator), `ItemConfigurationMemento`, `ConfigurationHistory` (Caretaker) (`PrintFlow.Web/Services/ItemConfigurationMemento.cs`) | Кнопка «Undo change» в конфигураторе каталога (`/catalog`): каждое изменение варианта/тиража/сгибов/услуг фиксируется в истории текущей сессии, откат восстанавливает предыдущее состояние. Снимки не сохраняются в БД. Находится в Web, так как это состояние UI-сессии | `tests/PrintFlow.Application.Tests/Editor/ConfigurationMementoTests.cs` |
| 14 | Composite | ✅ | `DocumentNode`, `DocumentSection`, `DocumentText`, `DocumentTable`, `DocumentTreeBuilder` (`PrintFlow.Application/Documents/DocumentTree.cs`) | Документ подтверждения заказа строится как дерево: разделы и вложенные разделы, текст, таблицы, из той же зафиксированной `OrderDocumentModel` | `tests/PrintFlow.Application.Tests/Documents/DocumentTreeTests.cs` |
| 15 | Visitor | ✅ | `IDocumentVisitor`, `RequiredFieldsVisitor`, `TextExtractionVisitor` (`PrintFlow.Application/Documents/DocumentTree.cs`) | Два независимых обхода дерева: `RequiredFieldsVisitor` перед генерацией любого формата отклоняет неполный документ (409 `DOCUMENT_INCOMPLETE`); `TextExtractionVisitor` строит текстовый формат `GET /orders/{id}/documents/txt` (`TextDocumentRenderer`, подкласс Factory Method `TextDocumentExportService`) | `tests/PrintFlow.Application.Tests/Documents/DocumentTreeTests.cs`; интеграционный `FullScenario_Configuration_To_Completed_With_Document` (txt) |

Этап 4 (черновик/позиции/макеты/concurrency) не добавляет новых паттернов GoF — это сценарное
CRUD-приложение, которое переиспользует паттерны этапов 2–3. Этап 5 добавляет Facade
(`CheckoutFacade`). Этап 6 добавляет State/Command/Observer (№ 9/10/11). Этап 7 добавляет
Factory Method/Prototype/Adapter (№ 2/3/5). Этап 8 добавляет Chain of Responsibility (№ 8) —
все 12 обязательных паттернов реализованы.

## Этап 4: черновик, позиции, макеты, concurrency

- Домен: `PrintFlow.Domain/Orders/{OrderEnums,OrderEntities}.cs` — `Order` (агрегат с явным
  `Version`, `EnsureEditable`/`EnsureArtworkReplaceable`/`CheckVersion`/`Touch`), `OrderItem`,
  `OrderItemService`, `Artwork`, `DeliveryAddress`.
- Приложение: `PrintFlow.Application/Orders/{OrderAppService,OrderDtos,IOrderRepository,
  IArtworkStorage,ArtworkValidation}.cs` — сценарии черновика, валидация PDF (NFR-06),
  пересчёт Subtotal/Discount/UrgencyFee/DeliveryFee/Total при любом изменении черновика.
- Инфраструктура: `PrintFlow.Infrastructure/Orders/{EfOrderRepository,FileSystemArtworkStorage,
  ArtworkStorageOptions}.cs`, `Persistence/Configurations/OrderConfigurations.cs` (частичный
  уникальный индекс одного активного `Draft`, `OwnsOne(...).ToJson()` для адреса доставки,
  `ValueGeneratedNever()` для всех ключей, назначаемых приложением — необходимо, чтобы EF Core
  корректно трактовал новые дочерние сущности, добавляемые в коллекции уже отслеживаемого
  агрегата, как `Added`, а не `Unchanged`/`Modified`).
- API: `PrintFlow.Api/Controllers/OrdersController.cs` — `[Authorize(Roles = Customer)]`,
  владелец ресурса определяется по `ClaimTypes.NameIdentifier`, запросы на чужой заказ получают
  404 (а не 403), чтобы не раскрывать существование ресурса.
- Проверено вручную через полный цикл Docker Compose + HTTP-запросы: регистрация/вход →
  создание черновика (идемпотентно) → добавление позиции → загрузка/скачивание PDF-макета →
  отклонение устаревшей версии (409 `ORDER_VERSION_CONFLICT`) → удаление позиции (каскадное
  удаление макетов с разрывом циклической FK `current_artwork_id` ↔ `artworks` перед удалением)
  → список заказов клиента.
- Тесты: `tests/PrintFlow.Domain.Tests/Orders/OrderTests.cs` — состояния редактируемости,
  замены макета, проверка версии, `Touch()`.

## Этап 5: котировки, оформление, снимки цен, идемпотентность

- Домен: `PrintFlow.Domain/Orders/OrderEntities.cs` — `Quote` (`Create`/`IsExpired`, привязана
  к версии заказа и тарифов, TTL 15 минут), `OrderPriceLine` (персистентный снимок строки цены),
  `IdempotencyRecord` (user+operation+key уникальны); `Order.EnsureCancellable`/`MarkSubmitted`/
  `MarkCancelled`; `OrderItem.Snapshot(...)` фиксирует конфигурацию/цену один раз при отправке.
- Приложение: `PrintFlow.Application/Orders/CheckoutFacade.cs` (Facade, см. карту паттернов) —
  `CreateQuoteAsync` (пересчитывает полную детализацию через `OrderAppService.
  BuildPriceBreakdownAsync`, переиспользующий Builder/Template Method/Decorator/Strategy
  калькуляторы по каждой позиции + `OrderPriceCalculator` для скидки/срочности/доставки),
  `SubmitAsync` (проверка котировки на просрочку/версию заказа/версию тарифов, требование
  непустого заказа с макетом на каждой позиции, фиксация снимков, номер заказа из
  последовательности БД `order_numbers`, персист `price_lines`), `CancelAsync`. Оба мутирующих
  метода идемпотентны: поиск `IdempotencyRecord` по (customerId, operation, key), сравнение
  хэша запроса — совпадение возвращает сохранённый ответ как есть, различие — 409
  `IDEMPOTENCY_KEY_REUSED`; запись идемпотентности сохраняется в той же транзакции
  (один вызов `SaveChangesAsync`), что и бизнес-изменения (NFR-03).
- Инфраструктура: `EfOrderRepository.{GetQuoteAsync,FindIdempotencyRecordAsync,
  NextOrderNumberAsync}`, `OrderConfigurations.cs` (`QuoteConfiguration`,
  `OrderPriceLineConfiguration`, `IdempotencyRecordConfiguration`), сиквенс БД `order_numbers`
  (`HasSequence<long>`), миграция `AddCheckout`.
- API: `OrdersController` — `POST /orders/{id}/quote` (201), `POST /orders/{id}/submit` и
  `POST /orders/{id}/cancel` (200, требуют заголовок `Idempotency-Key`, иначе 400
  `IDEMPOTENCY_KEY_REQUIRED`).
- Проверено вручную через Docker Compose: создание котировки → отклонение отправки без макета
  (400 `ARTWORK_REQUIRED`) → отклонение отправки с устаревшей котировкой после изменения
  черновика (409 `ORDER_VERSION_CONFLICT`) → успешная отправка со свежей котировкой (номер
  заказа, статус `Submitted`) → повтор того же запроса с тем же `Idempotency-Key` возвращает
  идентичный сохранённый ответ (не выполняет действие повторно) → тот же ключ с другим телом —
  409 `IDEMPOTENCY_KEY_REUSED` → отмена `Submitted`-заказа с `Idempotency-Key` → `Cancelled`.
- Тесты: `tests/PrintFlow.Domain.Tests/Orders/OrderTests.cs` (`EnsureCancellable`,
  `MarkSubmitted`, `MarkCancelled`) и `QuoteTests` (истечение срока действия котировки).

## Этап 6: состояния, команды оператора, история и уведомления

- Домен: `PrintFlow.Domain/Orders/States/OrderState.cs` (State) — `DraftState`/`SubmittedState`/
  `RequiresChangesState`/`AcceptedState`/`InProductionState`/`ReadyState`/`CompletedState`/
  `CancelledState`, каждый отвечает булевыми флагами (`CanEditDraft`, `CanCancel`, `CanAccept`,
  `CanRequestChanges`, `CanStartProduction`, `CanMarkReady`, `CanComplete`, `CanResubmit`
  и т.д.), `OrderStateFactory.Get(status)` — stateless-синглтоны. `Order` по-прежнему хранит
  `Status` как enum-колонку БД; guard-методы (`EnsureEditable`, `EnsureCancellable`,
  `EnsureAcceptable`, `EnsureRequestChangesAllowed`, `EnsureStartProductionAllowed`,
  `EnsureMarkReadyAllowed`, `EnsureCompleteAllowed`, `EnsureResubmittable`,
  `EnsureArtworksComplete`) делегируют текущему состоянию вместо `switch`.
  `PrintFlow.Domain/Orders/OrderObserver.cs` (Observer, Subject) — `IOrderObserver`,
  `Order.Subscribe`/`Notify` (приватный список подписчиков, не персистится); `Order.Accept`/
  `RequestChanges`/`StartProduction`/`MarkReady`/`Complete`/`Resubmit`/`MarkSubmitted`/
  `MarkCancelled` меняют `Status`, инкрементируют `Version` (`Touch`) и синхронно уведомляют
  подписчиков. `OrderHistory` и `Notification` — новые сущности.
- Приложение (Command, `PrintFlow.Application/Orders/Commands`) — `IOrderCommand` с единственным
  `ExecuteAsync()`; `SubmitOrderCommand` (проверка котировки/версии/макетов, фиксация снимков,
  номер заказа, `price_lines` — перенесено из `CheckoutFacade` этапа 5), `ResubmitOrderCommand`,
  `CancelOrderCommand`, `AcceptOrderCommand`, `RequestChangesOrderCommand`,
  `StartProductionOrderCommand`, `MarkReadyOrderCommand`, `CompleteOrderCommand`. Каждая команда
  сама подписывает `OrderObservers.AttachDefault(order, orders)` (история + уведомление) перед
  вызовом доменного перехода. `CheckoutFacade` (submit/resubmit/cancel) и новый
  `OperatorOrderAppService` (accept/request-changes/start-production/mark-ready/complete, плюс
  очередь `ListAsync`/`GetAsync`/`GetHistoryAsync`) конструируют нужную команду и выполняют её
  под общим `IdempotencyGuard` (вынесен из `CheckoutFacade` этапа 5, переиспользуется обоими
  сервисами — `TryReplayAsync`/`RecordPending`/`Hash`). Оператор не может выполнять действия
  над собственным заказом (`order.CustomerId == operatorId` → 403 `OWN_ORDER_FORBIDDEN`).
  `NotificationAppService`/`INotificationRepository` — инбокс клиента
  (`ListAsync`/`MarkReadAsync`).
- Инфраструктура: `EfOrderRepository.{ListForOperatorAsync,ListHistoryAsync}`,
  `EfNotificationRepository`, `OrderConfigurations.cs` (`OrderHistoryConfiguration`,
  `NotificationConfiguration`), миграция `AddOperatorWorkflow`.
- API: `OperatorController` (`[Authorize(Roles = Operator)]`) — `GET /operator/orders`,
  `GET /operator/orders/{id}`, `GET /operator/orders/{id}/history`,
  `POST /operator/orders/{id}/{accept|request-changes|start-production|mark-ready|complete}`
  (все мутирующие требуют `Idempotency-Key`). `OrdersController` — `POST /orders/{id}/resubmit`,
  `GET /orders/{id}/history`. `NotificationsController` (`[Authorize(Roles = Customer)]`) —
  `GET /notifications`, `POST /notifications/{id}/read`.
- Проверено вручную через Docker Compose — полный сценарий спецификации (раздел 11):
  конфигурация → котировка → отправка (`Submitted`, номер `PF-000001`) → возврат оператором
  без комментария отклонён (400 `COMMENT_REQUIRED`) → возврат с комментарием
  (`RequiresChanges`) → повторная отправка клиентом (`POST /resubmit`, без новой котировки) →
  принятие (`Accepted`) → производство (`InProduction`) → готовность (`Ready`) → завершение
  (`Completed`). После каждого перехода `GET /orders/{id}/history` содержит полную цепочку
  записей (actor/action/from→to/comment), `GET /notifications` — соответствующие уведомления
  клиенту; `POST /notifications/{id}/read` фиксирует `readAt`. Повтор `complete` с тем же
  `Idempotency-Key` возвращает тот же сохранённый ответ без повторного перехода. Попытка
  недопустимого перехода (`start-production` на `Completed`) отклонена 409
  `INVALID_STATE_TRANSITION` (конфликты состояния перенесены из 400 в 409 вместе с версией,
  согласно разделу 8 спецификации).
- Тесты: 22 новых в `tests/PrintFlow.Domain.Tests/Orders/OrderTests.cs` — guard-методы для
  каждого статуса (`EnsureAcceptable`, `EnsureRequestChangesAllowed`+`CommentRequired`,
  `EnsureStartProductionAllowed`, `EnsureMarkReadyAllowed`, `EnsureCompleteAllowed`,
  `EnsureResubmittable`, `EnsureArtworksComplete`), переходы (`Accept`, `RequestChanges`,
  `Complete`, `Resubmit`), и Observer (`Subscribe_NotifiesObserverOnStatusChange`,
  `Subscribe_PropagatesCommentForRequestChanges`). Итого 79 unit-тестов в проекте.

## Этап 7: HTML/PDF-документы и повтор заказа

- Приложение (Factory Method, `PrintFlow.Application/Documents`) — `IDocumentRenderer`
  (`ContentType`/`FileExtension`/`RenderAsync`), `OrderDocumentModel`/`OrderDocumentItemModel`
  (renderer-агностичная модель, построенная только из зафиксированных данных заказа —
  `Number`/`Status`/`SubmittedAt`/снимков позиций/`price_lines`-итогов, а не из живого каталога).
  `DocumentExportService` задаёт фиксированный процесс (`ExportAsync`: построить модель →
  `CreateRenderer()` → отрендерить), `HtmlDocumentExportService` переопределяет `CreateRenderer()`
  и создаёт `HtmlDocumentRenderer` напрямую (экранирование через `WebUtility.HtmlEncode`,
  NFR-07), `PdfDocumentExportService` получает PDF-рендерер (Adapter, см. ниже) через DI.
  `DocumentAppService` — сценарий `GET /orders/{id}/documents/{format}`: владелец/формат
  проверяются, документ доступен только после первой отправки (`order.Number != null`),
  результат кэшируется по (`orderId`, `format`, `templateVersion`) в `order_documents` и
  `IDocumentStorage`, повторные запросы отдают сохранённый файл без повторного рендеринга.
- Инфраструктура (Adapter) — `DocumentRendererAdapter : IDocumentRenderer`
  (`PrintFlow.Infrastructure/Documents`) адаптирует библиотеку **QuestPDF** (fluent/`IDocument`
  API, внутренний класс `QuestPdfOrderDocument`) к `IDocumentRenderer.RenderAsync`; остальной код
  не ссылается на QuestPDF напрямую. `FileSystemDocumentStorage` — локальное хранилище
  рендеренных файлов со случайными именами (аналогично `FileSystemArtworkStorage`, NFR-07/08).
  `OrderDocument` (`PrintFlow.Domain/Orders`) — новая сущность/таблица `order_documents`
  (`OrderConfigurations.OrderDocumentConfiguration`, уникальный индекс
  `(OrderId, Format, TemplateVersion)`), миграция `AddOrderDocuments`.
- Домен/приложение (Prototype) — `Order.CreateRepeatDraft(source, customerId)` и
  `OrderItem.CloneForRepeat()` (`PrintFlow.Domain/Orders/OrderEntities.cs`) копируют только
  конфигурацию позиции (`VariantId`/`Quantity`/`FoldCount`/`ServiceOptionIds`) в новые сущности
  с новыми идентификаторами; цена, снимок конфигурации, текущий макет и сами макеты явно не
  копируются (FR-14). `RepeatOrderCommand` (`PrintFlow.Application/Orders/Commands`) проверяет,
  что у клиента нет другого активного `Draft` (иначе 409 `ACTIVE_DRAFT_EXISTS`), создаёт черновик
  через Prototype, пересчитывает отображаемую цену каждой позиции и итоги заказа по **текущему**
  каталогу (переиспользуя `ConfigurationAppService`/`ItemPriceCalculatorFactory`/
  `OrderAppService.RecalculateAsync`), выполняется через `CheckoutFacade.RepeatAsync` под тем же
  `IdempotencyGuard`, что и submit/resubmit/cancel.
- API: `OrdersController` — `GET /orders/{id}/documents/{format}` (`html` или `pdf`, отдаёт файл
  как attachment через `contentType`/`fileName` из `IDocumentRenderer`), `POST /orders/{id}/repeat`
  (требует `Idempotency-Key`, 201 с новым `OrderDto`).
- Проверено вручную через Docker Compose: конфигурация → котировка → отправка → скачивание
  HTML-документа (валидный экранированный HTML с позициями/итогами) → скачивание PDF-документа
  (валидный поток `%PDF-`, сгенерированный QuestPDF) → повтор заказа (новый `Draft`, та же
  конфигурация позиции, `currentArtworkId`/цена не перенесены, пересчитаны по текущему каталогу)
  → повторный `repeat` для того же клиента отклонён 409 `ACTIVE_DRAFT_EXISTS` (активный черновик
  уже создан предыдущим повтором).
- Тесты: `OrderRepeatTests` в `tests/PrintFlow.Domain.Tests/Orders/OrderTests.cs` — Prototype
  создаёт независимый черновик для нужного клиента и клонирует только конфигурацию позиции,
  явно проверяя отсутствие цены/снимка/макета в копии. Итого 81 unit-тест в проекте.

## Этап 8: UI, интеграционные тесты, демонстрационный сценарий

- Chain of Responsibility (`PrintFlow.Domain/Configuration/PrintItemValidationChain.cs`) заменил
  плоский список валидаторов Builder. Заодно закрыт пробел: срочность (запрет для `Textured` и
  тиража > 1000, раздел 4) раньше нигде не проверялась на сервере.
- Оператору добавлены `GET /operator/orders/{id}/items/{itemId}/artworks/{artworkId}/content` и
  `GET /operator/orders/{id}/documents/{html|pdf}` (FR-10: скачивание макетов оператором).
- `orders.version` теперь настоящий concurrency-токен EF Core (`IsConcurrencyToken`);
  `DbUpdateConcurrencyException` превращается в 409 `ORDER_VERSION_CONFLICT`. Интеграционный тест
  параллельных изменений одной версии выявил, что до этого обе записи проходили (lost update).
- UI (`PrintFlow.Web`, Blazor Interactive Server без prerender, Bootstrap):

  | Экран | Маршрут | Роль |
  |-------|---------|------|
  | Вход / регистрация | `/login`, `/register` | все |
  | Каталог и конфигуратор с расчётом | `/catalog` | все (заказ — Customer) |
  | Черновик: позиции, макеты, срочность/получение/промокод, котировка, отправка | `/draft` | Customer |
  | Мои заказы с фильтром по статусу и пагинацией | `/orders` | Customer |
  | Карточка заказа: макеты, история, документ HTML/PDF, отмена, повторная отправка, повтор | `/orders/{id}` | Customer |
  | Уведомления | `/notifications` | Customer |
  | Очередь оператора | `/operator` | Operator |
  | Карточка проверки: макеты, принять/вернуть с комментарием, производство/готово/завершить | `/operator/orders/{id}` | Operator |

  UI скрывает недоступные действия, но решение всегда принимает API. Каждое мутирующее действие
  отправляет новый `Idempotency-Key`; ключ отправки заказа фиксируется на котировку.
- Образ Web: `docker-compose.yml` запускает его в `Production` (в опубликованном образе нет
  build-time манифеста статических ресурсов, который нужен `Development`), а Dockerfile не
  использует `--no-restore`, иначе в образ не попадает `_framework/blazor.web.js`.
- Интеграционные тесты: `tests/PrintFlow.IntegrationTests` (14 тестов, см. раздел «Тесты»).

### NFR-10: производительность расчёта

Стенд: Docker Compose (PostgreSQL + API в контейнерах), Windows, Intel Core i7-12800H (20 логических
ядер), клиент на той же машине. Нагрузка: `POST /api/v1/pricing/preview` (визитка, тираж 500, одна
услуга), 20 параллельных клиентов × 25 запросов = 500 запросов.
Результат: p50 ≈ 25 мс, **p95 ≈ 59 мс**, max ≈ 72 мс (цель ≤ 500 мс).

### Демонстрационный сценарий (UI)

1. `docker compose up --build`, открыть `http://localhost:8081`, зарегистрироваться (роль Customer).
2. Каталог → «Business Card», выбрать вариант, тираж 100, «Calculate price» (детализация без
   сохранения заказа) → «Add to draft order».
3. Черновик: загрузить PDF-макет (до 10 МиБ), при желании включить срочность/доставку/промокод
   `PRINT10` → «Save options» → «Get quote» → «Accept quote and submit order».
4. В другом браузере/окне войти оператором (`operator@printflow.local` / `Operator#12345`):
   очередь → «Review» → скачать макет → «Request changes» с комментарием.
5. Клиент: карточка заказа показывает комментарий оператора; загрузить новый макет → «Resubmit».
6. Оператор: «Accept» → «Start production» → «Mark ready» → «Complete».
7. Клиент: скачать подтверждение (HTML/PDF), посмотреть историю и уведомления, нажать «Repeat order»
   (новый черновик с той же конфигурацией, без цен/макетов/истории).

Каталог/конфигуратор и черновик с котировкой проверены в браузере через Docker Compose; операторские
экраны и весь остальной контракт покрыты интеграционными тестами на уровне HTTP API.
