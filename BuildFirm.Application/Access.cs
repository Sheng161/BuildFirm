using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using BuildFirm.Domain;
using Microsoft.Extensions.Logging;
using static BuildFirm.Domain.Rules;

namespace BuildFirm.Application;

public sealed class Actor
{
    internal Actor(int id, string login, Role role) => (Id, Login, Role) = (id, login, role);
    public int Id { get; }
    public string Login { get; }
    public Role Role { get; }
}

public static class Passwords
{
    private const int Iterations = 600_000;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        return $"{Convert.ToBase64String(salt)}.{Convert.ToBase64String(Derive(password, salt))}";
    }

    public static bool Verify(string password, string hash)
    {
        var parts = hash.Split('.');
        return CryptographicOperations.FixedTimeEquals(
            Derive(password, Convert.FromBase64String(parts[0])), Convert.FromBase64String(parts[1]));
    }

    private static byte[] Derive(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
}

public static class DebugTrace
{
    [Conditional("DEBUG")]
    public static void Operation(string operation, string correlationId) =>
        Debug.WriteLine($"BuildFirm {operation} {correlationId}");
}

public sealed class OperationRunner(IFirmStore store, TimeProvider clock, ILogger<OperationRunner> logger)
{
    public DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<T> WriteAsync<T>(Actor? actor, string operation, Func<IDataSession, Task<T>> action, params Role[] roles)
    {
        var correlationId = Guid.NewGuid().ToString("N");
        DebugTrace.Operation(operation, correlationId);
        try
        {
            var result = await store.WriteAsync(async db =>
            {
                if (roles.Length > 0)
                    await CheckAsync(db, actor, roles);
                var value = await action(db);
                db.Add(new AuditEntry { UserId = actor?.Id, Operation = operation, CorrelationId = correlationId, CreatedUtc = Now });
                return value;
            });
            logger.LogInformation("Committed {Operation} [{CorrelationId}]", operation, correlationId);
            return result;
        }
        catch (RuleException)
        {
            logger.LogWarning("Rejected and rolled back {Operation} [{CorrelationId}]", operation, correlationId);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed and rolled back {Operation} [{CorrelationId}]", operation, correlationId);
            throw;
        }
    }

    public Task<T> ReadAsync<T>(Actor actor, Func<IDataSession, Task<T>> query, params Role[] roles) =>
        store.ReadAsync(async db =>
        {
            await CheckAsync(db, actor, roles);
            return await query(db);
        });

    private static async Task CheckAsync(IDataSession db, Actor? actor, Role[] roles)
    {
        var account = actor is null ? null : await db.FindAsync<UserAccount>(actor.Id);
        Require(account is { Active: true } && account.Role == actor!.Role
            && (roles.Length == 0 || roles.Contains(account.Role)), "Недостаточно прав для этой операции.");
    }
}

public sealed record AccountDto(int Id, string Login, Role Role, bool Active);
public sealed record AuditDto(DateTime Date, int? UserId, string Operation, string CorrelationId);

public sealed class AuthService(OperationRunner runner, ILogger<AuthService> logger)
{
    private static readonly string DummyHash = Passwords.Hash(Guid.NewGuid().ToString("N"));

    public async Task<Actor> LoginAsync(string? login, string? password)
    {
        var normalized = Normalize(login);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
        var outcome = await runner.WriteAsync(null, "auth.attempt", async db =>
        {
            var now = runner.Now;
            var attempt = (await db.ListAsync<LoginAttempt>(a => a.LoginKey == key)).SingleOrDefault();
            var account = (await db.ListAsync<UserAccount>(u => u.Login == normalized)).SingleOrDefault();
            if (attempt?.LockedUntilUtc > now)
                return RecordOutcome(db, null, "auth.locked", now);
            if (attempt is null)
            {
                attempt = new LoginAttempt { LoginKey = key };
                db.Add(attempt);
            }
            if (attempt.LockedUntilUtc.HasValue)
            {
                attempt.Failures = 0;
                attempt.LockedUntilUtc = null;
            }
            var valid = Passwords.Verify(password ?? "", account?.PasswordHash ?? DummyHash);
            if (valid && account is { Active: true })
            {
                attempt.Failures = 0;
                return RecordOutcome(db, new Actor(account.Id, account.Login, account.Role), "auth.success", now);
            }
            attempt.Failures++;
            if (attempt.Failures >= 5)
                attempt.LockedUntilUtc = now.AddMinutes(15);
            return RecordOutcome(db, null, "auth.denied", now);
        });
        logger.Log(outcome.Actor is null ? LogLevel.Warning : LogLevel.Information,
            "Sign-in outcome {Operation} [{CorrelationId}]", outcome.Operation, outcome.CorrelationId);
        return outcome.Actor ?? throw new RuleException("Вход не выполнен. Проверьте данные или повторите попытку позже.");
    }

    public Task<List<AccountDto>> AccountsAsync(Actor actor) => runner.ReadAsync(actor, async db =>
        (await db.ListAsync<UserAccount>()).OrderBy(u => u.Login).Select(u => new AccountDto(u.Id, u.Login, u.Role, u.Active)).ToList(),
        Role.Administrator);

    public Task<List<AuditDto>> AuditAsync(Actor actor) => runner.ReadAsync(actor, async db =>
        (await db.ListAsync<AuditEntry>()).OrderByDescending(a => a.Id).Take(200)
            .Select(a => new AuditDto(a.CreatedUtc, a.UserId, a.Operation, a.CorrelationId)).ToList(), Role.Administrator);

    public Task AddAccountAsync(Actor actor, string login, string password, Role role) =>
        runner.WriteAsync(actor, "account.create", async db =>
        {
            login = Normalize(Required(login, "Логин"));
            Require(password.Length is >= 10 and <= 250, "Пароль должен содержать от 10 до 250 символов.");
            Require(Enum.IsDefined(role), "Выберите роль.");
            Require((await db.ListAsync<UserAccount>(u => u.Login == login)).Count == 0, "Такой логин уже существует.");
            db.Add(new UserAccount { Login = login, PasswordHash = Passwords.Hash(password), Role = role });
            return true;
        }, Role.Administrator);

    public Task SetActiveAsync(Actor actor, int id, bool active) =>
        runner.WriteAsync(actor, "account.active", async db =>
        {
            Require(id != actor.Id, "Свою учётную запись отключить нельзя.");
            var account = await db.FindAsync<UserAccount>(id) ?? throw new RuleException("Учётная запись не найдена.");
            account.Active = active;
            return true;
        }, Role.Administrator);

    private static LoginOutcome RecordOutcome(IDataSession db, Actor? actor, string operation, DateTime date)
    {
        var correlationId = Guid.NewGuid().ToString("N");
        db.Add(new AuditEntry { UserId = actor?.Id, Operation = operation, CreatedUtc = date, CorrelationId = correlationId });
        return new LoginOutcome(actor, operation, correlationId);
    }

    private sealed record LoginOutcome(Actor? Actor, string Operation, string CorrelationId);

    private static string Normalize(string? login) => (login ?? "").Trim().ToLowerInvariant();
}

public sealed class DiagnosticsService(OperationRunner runner, IRuntimeJournal journal)
{
    public Task<(string Path, string Content)> ReadAsync(Actor actor) =>
        runner.ReadAsync(actor, async _ => (journal.Path, await journal.ReadAsync()), Role.Administrator);
}
