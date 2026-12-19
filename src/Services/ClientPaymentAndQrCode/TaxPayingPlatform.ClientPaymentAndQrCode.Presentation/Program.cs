using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Scalar.AspNetCore;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Persistence.Seeders;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    // Ensures OpenAPI 3.1 (/openapi/v1.json & Scalar UI) documents TaxPaymentStatus as string enum values
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        // Mandatory for compliance with TaxPaymentStatus string enum in docs/contracts/openapi-client-payment.yaml
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    })
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var errors = context.ModelState
                .Where(kvp => kvp.Value?.Errors.Count > 0)
                .SelectMany(kvp => kvp.Value!.Errors.Select(e =>
                    string.IsNullOrWhiteSpace(e.ErrorMessage)
                        ? $"Invalid value for '{kvp.Key}'."
                        : e.ErrorMessage))
                .ToArray();

            var problem = new ProblemDetails
            {
                Type = "https://taxpayingplatform.local/errors/payment_instruction.validation_failed",
                Title = "Contract input data validation error",
                Status = StatusCodes.Status400BadRequest,
                Detail = errors.Length > 0
                    ? string.Join("; ", errors)
                    : "One or more contract validation errors occurred.",
                Instance = context.HttpContext.Request.Path
            };
            problem.Extensions["errorCode"] = "payment_instruction.validation_failed";

            return new ObjectResult(problem)
            {
                StatusCode = StatusCodes.Status400BadRequest,
                ContentTypes = { "application/problem+json" }
            };
        };
    });

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();

    await using var scope = app.Services.CreateAsyncScope();
    var seeder = scope.ServiceProvider.GetRequiredService<IPaymentDataSeeder>();
    await seeder.SeedAsync();
}

app.MapHealthChecks("/health/live");
app.MapControllers();

app.Run();

// Allows TaxPayingPlatform.ClientPaymentAndQrCode.IntegrationTests to boot the host inside WebApplicationFactory<Program>
public partial class Program { }
