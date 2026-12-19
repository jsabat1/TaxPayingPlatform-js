using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "client_payment");

            migrationBuilder.CreateTable(
                name: "IdempotentRequests",
                schema: "client_payment",
                columns: table => new
                {
                    IdempotencyKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestPath = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    RequestPayloadHash = table.Column<string>(type: "char(64)", fixedLength: true, maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ResponseStatusCode = table.Column<int>(type: "int", nullable: false),
                    ResponseLocation = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    ResponseBodyJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IdempotentRequests", x => new { x.IdempotencyKey, x.RequestPath });
                });

            migrationBuilder.CreateTable(
                name: "TaxPaymentInstructions",
                schema: "client_payment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MonthlyTaxSettlementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ObligationAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "char(3)", fixedLength: true, maxLength: 3, nullable: false),
                    MicroAccountNumber = table.Column<string>(type: "nvarchar(26)", maxLength: 26, nullable: false),
                    TaxAuthorityCode = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    PaymentDeadline = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    QrMicroAccountNumber = table.Column<string>(type: "nvarchar(26)", maxLength: 26, nullable: true),
                    QrAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    QrCurrency = table.Column<string>(type: "char(3)", fixedLength: true, maxLength: 3, nullable: true),
                    QrTaxAuthorityCode = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true),
                    QrPayload = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    QrGeneratedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    IsQrCodeDisplayed = table.Column<bool>(type: "bit", nullable: false),
                    PaymentReceiptReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ConfirmedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxPaymentInstructions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BankTransferAttempts",
                schema: "client_payment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BankingApplicationName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    InitiatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    IsConfirmed = table.Column<bool>(type: "bit", nullable: false),
                    InstructionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BankTransferAttempts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BankTransferAttempts_TaxPaymentInstructions_InstructionId",
                        column: x => x.InstructionId,
                        principalSchema: "client_payment",
                        principalTable: "TaxPaymentInstructions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BankTransferAttempts_InstructionId",
                schema: "client_payment",
                table: "BankTransferAttempts",
                column: "InstructionId");

            migrationBuilder.CreateIndex(
                name: "IX_IdempotentRequests_ExpiresAtUtc",
                schema: "client_payment",
                table: "IdempotentRequests",
                column: "ExpiresAtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BankTransferAttempts",
                schema: "client_payment");

            migrationBuilder.DropTable(
                name: "IdempotentRequests",
                schema: "client_payment");

            migrationBuilder.DropTable(
                name: "TaxPaymentInstructions",
                schema: "client_payment");
        }
    }
}
