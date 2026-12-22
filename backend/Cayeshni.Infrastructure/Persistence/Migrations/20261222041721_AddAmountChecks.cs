using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cayeshni.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAmountChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "CK_Transactions_TotalAmount_Positive",
                table: "Transactions",
                sql: "\"TotalAmount\" > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TransactionMembers_AmountOwed_NotNegative",
                table: "TransactionMembers",
                sql: "\"AmountOwed\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Settlements_Amount_Positive",
                table: "Settlements",
                sql: "\"Amount\" > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Settlements_DifferentPeople",
                table: "Settlements",
                sql: "\"PayerUserId\" <> \"PayeeUserId\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SettlementAllocations_AllocatedAmount_Positive",
                table: "SettlementAllocations",
                sql: "\"AllocatedAmount\" > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Transactions_TotalAmount_Positive",
                table: "Transactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TransactionMembers_AmountOwed_NotNegative",
                table: "TransactionMembers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Settlements_Amount_Positive",
                table: "Settlements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Settlements_DifferentPeople",
                table: "Settlements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SettlementAllocations_AllocatedAmount_Positive",
                table: "SettlementAllocations");
        }
    }
}
