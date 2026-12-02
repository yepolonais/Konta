using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Konta.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBudgetAccountOwnership : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MonthlyDisplaySections_Name",
                table: "MonthlyDisplaySections");

            migrationBuilder.DropIndex(
                name: "IX_BudgetPostCategoryMappings_CategoryId",
                table: "BudgetPostCategoryMappings");

            migrationBuilder.DropIndex(
                name: "IX_AnnualBudgetPosts_Name",
                table: "AnnualBudgetPosts");

            migrationBuilder.AddColumn<Guid>(
                name: "AccountId",
                table: "MonthlyDisplaySections",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AccountId",
                table: "BudgetPostCategoryMappings",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AccountId",
                table: "AnnualBudgetPosts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MonthlyDisplaySections_AccountId_Name",
                table: "MonthlyDisplaySections",
                columns: new[] { "AccountId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BudgetPostCategoryMappings_AccountId_CategoryId",
                table: "BudgetPostCategoryMappings",
                columns: new[] { "AccountId", "CategoryId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BudgetPostCategoryMappings_CategoryId",
                table: "BudgetPostCategoryMappings",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_AnnualBudgetPosts_AccountId_Name",
                table: "AnnualBudgetPosts",
                columns: new[] { "AccountId", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_AnnualBudgetPosts_Accounts_AccountId",
                table: "AnnualBudgetPosts",
                column: "AccountId",
                principalTable: "Accounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_BudgetPostCategoryMappings_Accounts_AccountId",
                table: "BudgetPostCategoryMappings",
                column: "AccountId",
                principalTable: "Accounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MonthlyDisplaySections_Accounts_AccountId",
                table: "MonthlyDisplaySections",
                column: "AccountId",
                principalTable: "Accounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AnnualBudgetPosts_Accounts_AccountId",
                table: "AnnualBudgetPosts");

            migrationBuilder.DropForeignKey(
                name: "FK_BudgetPostCategoryMappings_Accounts_AccountId",
                table: "BudgetPostCategoryMappings");

            migrationBuilder.DropForeignKey(
                name: "FK_MonthlyDisplaySections_Accounts_AccountId",
                table: "MonthlyDisplaySections");

            migrationBuilder.DropIndex(
                name: "IX_MonthlyDisplaySections_AccountId_Name",
                table: "MonthlyDisplaySections");

            migrationBuilder.DropIndex(
                name: "IX_BudgetPostCategoryMappings_AccountId_CategoryId",
                table: "BudgetPostCategoryMappings");

            migrationBuilder.DropIndex(
                name: "IX_BudgetPostCategoryMappings_CategoryId",
                table: "BudgetPostCategoryMappings");

            migrationBuilder.DropIndex(
                name: "IX_AnnualBudgetPosts_AccountId_Name",
                table: "AnnualBudgetPosts");

            migrationBuilder.DropColumn(
                name: "AccountId",
                table: "MonthlyDisplaySections");

            migrationBuilder.DropColumn(
                name: "AccountId",
                table: "BudgetPostCategoryMappings");

            migrationBuilder.DropColumn(
                name: "AccountId",
                table: "AnnualBudgetPosts");

            migrationBuilder.CreateIndex(
                name: "IX_MonthlyDisplaySections_Name",
                table: "MonthlyDisplaySections",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BudgetPostCategoryMappings_CategoryId",
                table: "BudgetPostCategoryMappings",
                column: "CategoryId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AnnualBudgetPosts_Name",
                table: "AnnualBudgetPosts",
                column: "Name",
                unique: true);
        }
    }
}
