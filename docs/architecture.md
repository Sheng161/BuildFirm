# Архитектура · ЛР № 11–14

```text
BuildFirm.sln
├── BuildFirm.Domain          сущности, статусы, денежные правила
├── BuildFirm.Application     DTO, сценарии, роли, порты хранения
├── BuildFirm.Infrastructure   EF Core, SQLite, посев, ILogger
├── BuildFirm.Desktop          AXAML, ViewModel, подключение DI
└── BuildFirm.Tests            xUnit с временными БД
```

```mermaid
flowchart LR
    View["Avalonia AXAML"] --> VM["Команды ViewModel"]
    VM -->|"спрос / ввод DTO"| Service["Сервисы Application"]
    Service --> Rules["Правила Domain"]
    Service --> Port["IFirmStore / IDataSession"]
    Port --> EF["FirmContext / EF Core"]
    EF --> SQLite[("SQLite")]
    Service --> Log["ILogger / журнал"]
    EF --> Log
```

Desktop регистрирует зависимости в `Program`. Команды передают идентификаторы, введённые данные и актор текущего сеанса сервисам. Сервисы возвращают типизированные проекции. При чтении составной карточки используется снимок данных в транзакции. При записи SQLite берёт блокировку записи до чтения остатков или статусов. Контекст создаётся для каждой операции. Рабочий поток выполняет обращения SQLite и PBKDF2, пока диспетчер Avalonia обслуживает окно.

```mermaid
erDiagram
    CUSTOMER ||--o{ CONSTRUCTION_PROJECT : "заказывает"
    CUSTOMER ||--o{ CONTRACT : "подписывает"
    CONSTRUCTION_PROJECT ||--o{ CONTRACT : "содержит"
    CONSTRUCTION_PROJECT ||--o{ WORK_ORDER : "планирует"
    CONTRACT ||--o{ WORK_ORDER : "включает"
    WORK_ORDER ||--o| ACCEPTANCE_ACT : "принимается"
    ACCEPTANCE_ACT ||--o| INVOICE : "основание"
    CONTRACT ||--o{ INVOICE : "оплачивается"
    INVOICE ||--o{ PAYMENT : "погашается"
    MATERIAL ||--o{ MATERIAL_BATCH : "поступает"
    MATERIAL_BATCH ||--o{ STOCK_MOVEMENT : "изменяется"
    WORK_ORDER o|--o{ STOCK_MOVEMENT : "списание"
    CONSTRUCTION_PROJECT ||--o{ BUDGET_REQUEST : "финансируется"
    USER_ACCOUNT o|--o{ AUDIT_ENTRY : "действие"
```

`LoginAttempt` хранит хэш нормализованного ключа входа, счётчик и срок блокировки. Денежные столбцы хранят целые копейки `long`. Процент аванса хранится в базисных пунктах. У наряда один акт, у акта один счёт, у счёта несколько платежей. Журналы связаны с актуальными документами через внешние ключи. Для нового учебного файла применяется `EnsureCreatedAsync` и идемпотентный посев. Изменения схемы в следующих версиях потребуют миграций.

[Исключения Git](../.gitignore) охватывают локальные базы, журналы, `bin`, `obj` и типовые файлы секретов.
