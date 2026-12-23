using CloudCrate.Application.Contracts;

namespace CloudCrate.Application.Contracts;

public sealed record EnvironmentOperationDto(
    EnvironmentSummaryDto Environment,
    OperationReferenceDto Operation);
