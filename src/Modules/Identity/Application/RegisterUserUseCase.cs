using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Identity.Infrastructure.EmailSending;
using Fecha11.Shared.Contracts.Users;
using Hangfire;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Fecha11.Modules.Identity.Application;

/// <summary>Resultado possível de <see cref="RegisterUserUseCase"/>.</summary>
public enum RegisterUserOutcome
{
    Created,
    EmailAlreadyRegistered,
    ValidationFailed,
}

/// <summary>
/// Resultado de <see cref="RegisterUserUseCase.ExecuteAsync"/> — carrega só os
/// dados relevantes para o <c>Outcome</c> (controller traduz em
/// <c>IActionResult</c>/Problem Details, nunca decide regra de negócio).
/// </summary>
public sealed class RegisterUserResult
{
    private RegisterUserResult(
        RegisterUserOutcome outcome,
        Guid userId,
        string? email,
        IReadOnlyList<IdentityError> errors)
    {
        Outcome = outcome;
        UserId = userId;
        Email = email;
        Errors = errors;
    }

    public RegisterUserOutcome Outcome { get; }

    public Guid UserId { get; }

    public string? Email { get; }

    public IReadOnlyList<IdentityError> Errors { get; }

    public static RegisterUserResult Created(Guid userId, string email) =>
        new(RegisterUserOutcome.Created, userId, email, []);

    public static RegisterUserResult EmailAlreadyRegistered() =>
        new(RegisterUserOutcome.EmailAlreadyRegistered, default, null, []);

    public static RegisterUserResult ValidationFailed(IEnumerable<IdentityError> errors) =>
        new(RegisterUserOutcome.ValidationFailed, default, null, errors.ToArray());
}

/// <summary>
/// Caso de uso de cadastro (R1, R2, R3, R8 — `.specs/0002-user-registration-email-verification.md`).
/// Extraído do <c>AuthController</c> (antes gordo, com toda a orquestração no
/// Presentation — `.docs/DEVELOPMENT.md`/`.docs/ARCHITECTURE.md`): o
/// controller agora só valida o request, chama <see cref="ExecuteAsync"/> e
/// traduz o <see cref="RegisterUserResult"/> em <c>IActionResult</c>.
///
/// Cria o <c>ApplicationUser</c> e o <c>UserProfile</c> inicial numa única
/// transação (ADR 0008): se a criação do perfil falhar, o usuário Identity
/// não fica órfão sem perfil.
/// </summary>
public sealed class RegisterUserUseCase(
    UserManager<ApplicationUser> userManager,
    DbContext dbContext,
    IUserProfileInitializer userProfileInitializer,
    IBackgroundJobClient backgroundJobClient,
    ILogger<RegisterUserUseCase> logger)
{
    public async Task<RegisterUserResult> ExecuteAsync(
        string fullName,
        string email,
        string password,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            // UserName sempre igual a Email: é o que torna a unicidade de
            // e-mail real no índice único do banco (ver ApplicationUser).
            UserName = email,
            Email = email,
        };

        IdentityResult createResult;

        try
        {
            createResult = await userManager.CreateAsync(user, password);
        }
        catch (DbUpdateException dbUpdateException) when (IsUniqueViolation(dbUpdateException))
        {
            // R2: duas requisições concorrentes com o mesmo e-mail passam
            // pela checagem em memória do UserManager, e só o índice único
            // do Postgres rejeita a segunda (23505 — unique_violation). É o
            // mesmo cenário de e-mail duplicado, só descoberto um passo mais
            // tarde — mesmo resultado genérico usado abaixo para o caso
            // detectado via IdentityResult.Errors.
            //
            // Filtrado pelo SqlState (não "qualquer DbUpdateException"): um
            // DbUpdateException que não seja unique_violation (ex.: falha de
            // conexão, violação de outra constraint) não pode ser mascarado
            // como "e-mail duplicado" — deve propagar e virar erro genérico
            // de servidor (bug do ciclo de revisão do Advisor).
            await transaction.RollbackAsync(cancellationToken);

            return RegisterUserResult.EmailAlreadyRegistered();
        }

        if (!createResult.Succeeded)
        {
            await transaction.RollbackAsync(cancellationToken);

            // R2: nunca diferenciar qual dado colidiu (e-mail ou username) —
            // sempre o mesmo resultado genérico.
            if (createResult.Errors.Any(error => error.Code is "DuplicateUserName" or "DuplicateEmail"))
            {
                return RegisterUserResult.EmailAlreadyRegistered();
            }

            return RegisterUserResult.ValidationFailed(createResult.Errors);
        }

        await userProfileInitializer.CreateInitialProfileAsync(user.Id, fullName, cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        // Enfileirado só depois do commit — nunca antes, para não enfileirar
        // um job referente a um usuário que acabou não existindo (ADR 0008 /
        // plano da spec 0002, seção "Decisões").
        backgroundJobClient.Enqueue<SendVerificationEmailJob>(
            job => job.ExecuteAsync(user.Id, CancellationToken.None));

        logger.LogInformation("Usuário {UserId} cadastrado.", user.Id);

        return RegisterUserResult.Created(user.Id, user.Email!);
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
