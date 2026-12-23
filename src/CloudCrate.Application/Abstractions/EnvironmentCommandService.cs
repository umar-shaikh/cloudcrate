using CloudCrate.Application.Contracts;

namespace CloudCrate.Application.Abstractions;

public enum CommandErrorType
{
    Validation,
    NotFound,
    Conflict,
    InvalidState
}

public sealed record CommandError(
    CommandErrorType Type,
    string Code,
    string Message);

public sealed record CommandResult<T>(T? Value, CommandError? Error)
{
    public bool IsSuccess => Error is null;
}

public static class CommandResult
{
    public static CommandResult<T> Success<T>(T value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new CommandResult<T>(value, null);
    }

    public static CommandResult<T> Failure<T>(CommandErrorType type, string code, string message)
    {
        return new CommandResult<T>(default, new CommandError(type, code, message));
    }
}

public sealed record CreateEnvironmentCommand(
    string? Name,
    string? ApplicationId,
    string? Version,
    string? Description,
    int? LifetimeMinutes);

public interface IEnvironmentCommandService
{
    Task<CommandResult<EnvironmentOperationDto>> CreateAsync(
        CreateEnvironmentCommand command,
        CancellationToken cancellationToken);

    Task<CommandResult<EnvironmentOperationDto>> RequestDeletionAsync(
        Guid environmentId,
        CancellationToken cancellationToken);

    Task<CommandResult<EnvironmentOperationDto>> RestartAsync(
        Guid environmentId,
        CancellationToken cancellationToken);

    Task<CommandResult<EnvironmentOperationDto>> RedeployAsync(
        Guid environmentId,
        string? version,
        CancellationToken cancellationToken);

    Task<CommandResult<EnvironmentDetailDto>> ExtendAsync(
        Guid environmentId,
        int additionalMinutes,
        CancellationToken cancellationToken);
}
