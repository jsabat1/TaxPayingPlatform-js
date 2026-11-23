using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Abstractions.Messaging;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.DTOs;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Commands;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Queries;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Persistence.Seeders;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();

// CQRS Write Path (Commands)
builder.Services.AddScoped<ICommandHandler<CreateTaxPaymentInstructionCommand, TaxPaymentInstructionDto>, CreateTaxPaymentInstructionCommandHandler>();
builder.Services.AddScoped<ICommandHandler<GenerateBankingPaymentQrCodeCommand, TaxPaymentInstructionDto>, GenerateBankingPaymentQrCodeCommandHandler>();
builder.Services.AddScoped<ICommandHandler<InitiateBankTransferViaQrCodeCommand, TaxPaymentInstructionDto>, InitiateBankTransferViaQrCodeCommandHandler>();
builder.Services.AddScoped<ICommandHandler<ConfirmTaxPaymentCompletionCommand, TaxPaymentInstructionDto>, ConfirmTaxPaymentCompletionCommandHandler>();
builder.Services.AddScoped<ICommandHandler<MarkTaxObligationAsOverdueCommand, TaxPaymentInstructionDto>, MarkTaxObligationAsOverdueCommandHandler>();
builder.Services.AddScoped<ICommandHandler<DeleteTaxPaymentInstructionCommand, bool>, DeleteTaxPaymentInstructionCommandHandler>();

// CQRS Read Path (Queries)
builder.Services.AddScoped<IQueryHandler<GetAllTaxPaymentInstructionsQuery, IReadOnlyList<TaxPaymentInstructionDto>>, GetAllTaxPaymentInstructionsQueryHandler>();
builder.Services.AddScoped<IQueryHandler<GetTaxPaymentInstructionByIdQuery, TaxPaymentInstructionDto?>, GetTaxPaymentInstructionByIdQueryHandler>();
builder.Services.AddScoped<IQueryHandler<GetTaxPaymentInstructionsByClientIdQuery, IReadOnlyList<TaxPaymentInstructionDto>>, GetTaxPaymentInstructionsByClientIdQueryHandler>();

builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    await using var scope = app.Services.CreateAsyncScope();
    var seeder = scope.ServiceProvider.GetRequiredService<IPaymentDataSeeder>();
    await seeder.SeedAsync();
}

app.UseHttpsRedirection();
app.MapControllers();

app.Run();