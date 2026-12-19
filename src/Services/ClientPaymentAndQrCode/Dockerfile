# Stage 1: Build and publish using the full .NET 10 SDK image
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy only .csproj files first (maximizes Docker layer caching for dotnet restore
# and physically guarantees FF-05 isolation from other microservices)
COPY ["src/Services/ClientPaymentAndQrCode/TaxPayingPlatform.ClientPaymentAndQrCode.Domain/TaxPayingPlatform.ClientPaymentAndQrCode.Domain.csproj", "Services/ClientPaymentAndQrCode/TaxPayingPlatform.ClientPaymentAndQrCode.Domain/"]
COPY ["src/Services/ClientPaymentAndQrCode/TaxPayingPlatform.ClientPaymentAndQrCode.Application/TaxPayingPlatform.ClientPaymentAndQrCode.Application.csproj", "Services/ClientPaymentAndQrCode/TaxPayingPlatform.ClientPaymentAndQrCode.Application/"]
COPY ["src/Services/ClientPaymentAndQrCode/TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure/TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.csproj", "Services/ClientPaymentAndQrCode/TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure/"]
COPY ["src/Services/ClientPaymentAndQrCode/TaxPayingPlatform.ClientPaymentAndQrCode.Presentation/TaxPayingPlatform.ClientPaymentAndQrCode.Presentation.csproj", "Services/ClientPaymentAndQrCode/TaxPayingPlatform.ClientPaymentAndQrCode.Presentation/"]

RUN dotnet restore "Services/ClientPaymentAndQrCode/TaxPayingPlatform.ClientPaymentAndQrCode.Presentation/TaxPayingPlatform.ClientPaymentAndQrCode.Presentation.csproj"

# Copy the microservice source tree and publish Release binaries
COPY ["src/Services/ClientPaymentAndQrCode/", "Services/ClientPaymentAndQrCode/"]
RUN dotnet publish "Services/ClientPaymentAndQrCode/TaxPayingPlatform.ClientPaymentAndQrCode.Presentation/TaxPayingPlatform.ClientPaymentAndQrCode.Presentation.csproj" \
    -c Release \
    -o /app/publish \
    /p:UseAppHost=false

# Stage 2: Lean ASP.NET Core runtime image without SDK or root privileges
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

EXPOSE 8080
USER $APP_UID

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "TaxPayingPlatform.ClientPaymentAndQrCode.Presentation.dll"]
