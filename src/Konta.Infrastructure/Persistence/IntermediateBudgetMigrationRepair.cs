using Microsoft.EntityFrameworkCore;

namespace Konta.Infrastructure.Persistence;

public static class IntermediateBudgetMigrationRepair
{
    private const string FirstMigration = "20261201231301_AddBudgetAccountOwnership";
    private const string SecondMigration = "20261201231409_AddBudgetAccountOwnership";
    private const string CurrentMigration = "20261201231905_AddBudgetAccountOwnership";

    public static async Task<bool> ApplyAsync(KontaDbContext db, CancellationToken cancellationToken)
    {
        var applied = (await db.Database.GetAppliedMigrationsAsync(cancellationToken)).ToHashSet();
        if (applied.Contains(CurrentMigration) || (!applied.Contains(FirstMigration) && !applied.Contains(SecondMigration)))
            return false;
        if (!applied.Contains(FirstMigration) || !applied.Contains(SecondMigration))
            throw new InvalidOperationException("L'historique des migrations budgétaires intermédiaires est incomplet. Restaurez une sauvegarde ou examinez le schéma avant de continuer.");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        applied = (await db.Database.GetAppliedMigrationsAsync(cancellationToken)).ToHashSet();
        if (applied.Contains(CurrentMigration))
            return false;

        var expectedSchemaParts = await db.Database.SqlQueryRaw<int>("""
            SELECT (
                (SELECT COUNT(*) FROM pragma_table_info('AnnualBudgetPosts')
                    WHERE name = 'AccountId' AND "notnull" = 0)
              + (SELECT COUNT(*) FROM pragma_table_info('MonthlyDisplaySections')
                    WHERE name = 'AccountId' AND "notnull" = 0)
              + (SELECT COUNT(*) FROM pragma_foreign_key_list('AnnualBudgetPosts')
                    WHERE "table" = 'Accounts' AND "from" = 'AccountId' AND "to" = 'Id' AND on_delete = 'RESTRICT')
              + (SELECT COUNT(*) FROM pragma_foreign_key_list('MonthlyDisplaySections')
                    WHERE "table" = 'Accounts' AND "from" = 'AccountId' AND "to" = 'Id' AND on_delete = 'RESTRICT')
            ) AS "Value"
            """).SingleAsync(cancellationToken);
        if (expectedSchemaParts != 4)
            throw new InvalidOperationException("Le schéma des migrations budgétaires intermédiaires est inattendu. Restaurez une sauvegarde ou examinez le schéma avant de continuer.");

        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "BudgetPostCategoryMappings" ADD COLUMN "AccountId" TEXT NULL
                REFERENCES "Accounts" ("Id") ON DELETE RESTRICT;
            UPDATE "BudgetPostCategoryMappings"
                SET "AccountId" = (SELECT "AccountId" FROM "AnnualBudgetPosts"
                                   WHERE "Id" = "BudgetPostCategoryMappings"."AnnualBudgetPostId");
            DROP INDEX "IX_MonthlyDisplaySections_Name";
            DROP INDEX "IX_BudgetPostCategoryMappings_CategoryId";
            DROP INDEX "IX_AnnualBudgetPosts_Name";
            CREATE UNIQUE INDEX "IX_MonthlyDisplaySections_AccountId_Name"
                ON "MonthlyDisplaySections" ("AccountId", "Name");
            CREATE UNIQUE INDEX "IX_BudgetPostCategoryMappings_AccountId_CategoryId"
                ON "BudgetPostCategoryMappings" ("AccountId", "CategoryId");
            CREATE INDEX "IX_BudgetPostCategoryMappings_CategoryId"
                ON "BudgetPostCategoryMappings" ("CategoryId");
            CREATE UNIQUE INDEX "IX_AnnualBudgetPosts_AccountId_Name"
                ON "AnnualBudgetPosts" ("AccountId", "Name");
            INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
                SELECT '20261201231905_AddBudgetAccountOwnership', "ProductVersion"
                FROM "__EFMigrationsHistory"
                WHERE "MigrationId" = '20261201231409_AddBudgetAccountOwnership';
            """, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
