using TaxPayingPlatform.ClientPaymentAndQrCode.Application;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Persistence.Seeders;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddApplication();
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