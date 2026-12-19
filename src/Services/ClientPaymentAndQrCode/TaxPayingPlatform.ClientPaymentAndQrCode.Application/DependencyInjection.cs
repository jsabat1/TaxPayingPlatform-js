using Microsoft.Extensions.DependencyInjection;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Abstractions.Messaging;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.DTOs;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Commands;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Queries;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // CQRS Write Path (Commands)
        services.AddScoped<ICommandHandler<CreateTaxPaymentInstructionCommand, TaxPaymentInstructionDto>, CreateTaxPaymentInstructionCommandHandler>();
        services.AddScoped<ICommandHandler<GenerateBankingPaymentQrCodeCommand, TaxPaymentInstructionDto>, GenerateBankingPaymentQrCodeCommandHandler>();
        services.AddScoped<ICommandHandler<InitiateBankTransferViaQrCodeCommand, TaxPaymentInstructionDto>, InitiateBankTransferViaQrCodeCommandHandler>();
        services.AddScoped<ICommandHandler<ConfirmTaxPaymentCompletionCommand, TaxPaymentInstructionDto>, ConfirmTaxPaymentCompletionCommandHandler>();
        services.AddScoped<ICommandHandler<MarkTaxObligationAsOverdueCommand, TaxPaymentInstructionDto>, MarkTaxObligationAsOverdueCommandHandler>();
        services.AddScoped<ICommandHandler<DeleteTaxPaymentInstructionCommand, bool>, DeleteTaxPaymentInstructionCommandHandler>();

        // CQRS Read Path (Queries)
        services.AddScoped<IQueryHandler<GetAllTaxPaymentInstructionsQuery, IReadOnlyList<TaxPaymentInstructionDto>>, GetAllTaxPaymentInstructionsQueryHandler>();
        services.AddScoped<IQueryHandler<GetTaxPaymentInstructionByIdQuery, TaxPaymentInstructionDto?>, GetTaxPaymentInstructionByIdQueryHandler>();
        services.AddScoped<IQueryHandler<GetTaxPaymentInstructionsByClientIdQuery, IReadOnlyList<TaxPaymentInstructionDto>>, GetTaxPaymentInstructionsByClientIdQueryHandler>();

        return services;
    }
}
