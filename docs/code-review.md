# Обзор кода · ЛР № 10 и № 20

| Проверка | Реализация |
| --- | --- |
| Имена C# и зависимости | `Program.Main` собирает DI. Сервисы и порты используют PascalCase, параметры и локальные значения camelCase. [Program](../BuildFirm.Desktop/Program.cs), [регистрация](../BuildFirm.Infrastructure/Startup.cs), [порты](../BuildFirm.Application/Storage.cs) |
| Async | Команды используют `AsyncRelayCommand`, модели ждут завершения сервиса. SQLite выполняется в рабочем потоке, потому что операции провайдера SQLite могут выполняться синхронно. [ScreenViewModel](../BuildFirm.Desktop/ViewModels/Presentation.cs), [SqliteFirmStore](../BuildFirm.Infrastructure/FirmContext.cs) |
| Валидация, null | `ProjectsService.UpdateAsync` проверяет поля, заказчика и сроки. `ContractsService.CreateAsync` проверяет выбранный объект до чтения его параметров. `RegisterAsync` проверяет nullable-способ оплаты перед записыванием. [Сервисы договора](../BuildFirm.Application/ContractsService.cs), [бухгалтерия](../BuildFirm.Application/FinanceService.cs) |
| Денежные суммы | `ContractCalculator.Calculate` применяется в предпросмотре и при сохранении. `Rules.Cents` проверяет точность без округления. Сервис повторно читает смету и допработы из SQLite. [Расчёт](../BuildFirm.Application/ContractsService.cs), [копейки](../BuildFirm.Domain/Rules.cs) |
| Запросы, транзакции | `ListAsync` применяет предикат EF в SQLite. Уникальные индексы дублируют критические проверки. `WriteAsync` начинает транзакцию до проверок. Составные реестры учебного объёма собираются из наборов данных в памяти. [Модель и транзакции](../BuildFirm.Infrastructure/FirmContext.cs) |
| Доступ и исключения | `OperationRunner.CheckAsync` загружает текущую учётку по ID. `WriteAsync` пишет корреляцию, ошибки и аудит. `PerformAsync` показывает сообщения валидации. [Доступ](../BuildFirm.Application/Access.cs), [интерфейс](../BuildFirm.Desktop/ViewModels/Presentation.cs) |

## Замечания, найденные при разработке

- Изначальный транзитивный пакет SQLite 2.1.11 получил предупреждение NuGet. Зависимость обновлена до 2.1.14, новая версия закреплена. [Проект Infrastructure](../BuildFirm.Infrastructure/BuildFirm.Infrastructure.csproj)
- Сборка в ограниченном окружении упала внутри задачи статистики Avalonia при попытке записи вне каталога проекта. Задача отключена в Desktop-проекте. [Проект Desktop](../BuildFirm.Desktop/BuildFirm.Desktop.csproj)
- В точке запуска тип `Application` конфликтовал с одноимённым пространством имён. Базовый тип указан как `Avalonia.Application`. [App](../BuildFirm.Desktop/App.axaml.cs)
- Тест отката провоцирует отказ вставки аудита после сохранения счёта внутри транзакции. Проверяются отсутствие счёта и предыдущие статусы. [Интеграционные тесты](../BuildFirm.Tests/FirmTests.cs)

Для больших реестров понадобятся постраничная выдача, серверные агрегаты SQLite и замеры на репрезентативном объёме. Здесь зафиксированы наблюдения при разработке и проверке кода.
