# Отладка · ЛР № 15–19

Используйте конфигурацию **Debug** и отдельную базу из [README](../README.md). В IDE установите переменную `BUILDFIRM_DB` на полный путь к файлу в новом каталоге и запустите `BuildFirm.Desktop`. Возьмите исходные данные из [сценария](screenshots.md).

| ЛР | Действие | Точки останова и переменные |
| --- | --- | --- |
| 15 | Войдите и откройте новый договор. Измените скидку | `ContractsViewModel.Preview`, `ContractCalculator.Calculate`. Проверьте `estimate`, `extras`, `discount`, `total` |
| 16 | Сохраните договор. Сравните результат при сохранении и в предпросмотре | `ContractsService.CreateAsync`, перед `db.SaveAsync()`. Просмотрите `input.ProjectId`, `project.Estimate`, `project.Extras`, `total`, `contract.Total` в копейках |
| 17 | Утвердите акт и передайте его в бухгалтерию дважды | `EngineeringService.TransferAsync`, перед сохранением. Просмотрите `act.Id`, `existing`, `invoice.ActId`, `contract.Status`. Повтор вернёт существующий счёт |
| 18 | Попытайтесь сохранить платёж без способа, затем проведите частичный и окончательный платежи | `AccountingService.RegisterAsync`, `TryCloseAsync`. Просмотрите `method`, `paid`, `cents`, `invoice.Status`. Для отката запустите `dotnet test --filter FullyQualifiedName~Failed_audit_insert` |
| 19 | Сверьте исполнение команд и события транзакций | `OperationRunner.WriteAsync`, `SqliteFirmStore.WriteAsync`. Посмотрите `operation`, `correlationId`, вызовы `SaveChangesAsync` и `CommitAsync` |

В окне Output отладчика найдите записи `Debug.WriteLine`. Перед операциями `DebugTrace.Operation` даёт короткую метку с идентификатором. В Release компилятор пропускает вызов этого helper благодаря `[Conditional("DEBUG")]`. Файловый журнал через `ILogger` доступен в обеих конфигурациях.

Войдите как `admin`, выберите **Журнал запуска → Лог приложения и EF Core**. Кнопка **Обновить** перечитывает последние строки реального файла. Для изучения журнала из Terminal используйте `tail -n 100 "$buildfirm_demo/buildfirm.db.log"` после запуска на отдельной базе. Сверьте категории `BuildFirm.Application.OperationRunner` и `Microsoft.EntityFrameworkCore.Database`, маркировки `Committed` и `Rejected and rolled back` или `Failed and rolled back`. Для успешной операции идентификатор можно найти в аудите.
