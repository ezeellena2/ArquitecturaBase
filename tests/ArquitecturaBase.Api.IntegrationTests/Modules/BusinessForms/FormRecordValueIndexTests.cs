using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

[Collection(ApiTestGroup.Name)]
public sealed class FormRecordValueIndexTests(ApiFactory factory)
{
    private const string PreviousMigration = "20261209014309_AddBusinessFormsCoreScalabilityIndexes";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_migration_adds_and_rolls_back_the_four_partial_value_indexes()
    {
        var connection = factory.NewDatabaseConnectionString("record_value_indexes");
        await using var scope = factory.Services.CreateAsyncScope();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>(scope.ServiceProvider.GetRequiredService<DbContextOptions<ApplicationDbContext>>())
            .UseNpgsql(connection).Options;
        await using var db = new ApplicationDbContext(options);
        var migrator = db.GetService<IMigrator>();

        try
        {
            await migrator.MigrateAsync(PreviousMigration, Ct);
            var generalIndex = Assert.Single(await ReadIndexesAsync(db));
            Assert.StartsWith("CREATE INDEX \"IX_BusinessFormRecordValues_DefinitionId_FieldId\" ", generalIndex, StringComparison.Ordinal);

            await migrator.MigrateAsync(cancellationToken: Ct);
            var indexes = await ReadIndexesAsync(db);
            Assert.Contains(generalIndex, indexes);

            foreach (var (suffix, column) in new[] { ("Choice", "ChoiceId"), ("Decimal", "DecimalValue"), ("Date", "DateValue"), ("Boolean", "BooleanValue") })
            {
                var index = Assert.Single(indexes, definition => definition.StartsWith($"CREATE INDEX \"{IndexName(suffix)}\" ", StringComparison.Ordinal));
                Assert.Contains($"""("DefinitionId", "FieldId", "{column}") WHERE ("{column}" IS NOT NULL)""", index, StringComparison.Ordinal);
            }

            await migrator.MigrateAsync(PreviousMigration, Ct);
            Assert.Equal(generalIndex, Assert.Single(await ReadIndexesAsync(db)));
        }
        finally
        {
            await db.Database.EnsureDeletedAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Selective_filters_use_the_typed_indexes_in_PostgreSQL()
    {
        var publisher = await FormDashboardScenario.PersonAsync(factory, "Filtros por valor", [BusinessFormsPermissions.RecordsRead], Ct);
        var (definitionId, matchingId, conditions) = await SeedFormAsync(publisher, 2_000);
        await SeedFormAsync(publisher, 3_000);

        await factory.ExecuteScopeAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var definition = await services.GetRequiredService<IFormResponseReader>().FindDefinitionAsync(definitionId, Ct);
            Assert.NotNull(definition);
            await db.Database.ExecuteSqlRawAsync("""ANALYZE "BusinessFormRecords", "BusinessFormRecordValues" """, Ct);
            await db.Database.OpenConnectionAsync(Ct);
            try
            {
                foreach (var (index, condition) in conditions)
                {
                    var query = FormResponseQuery.Filter(db, definition, new ListFormRecordsRequest { Conditions = [condition] })
                        .Select(record => record.Id);
                    Assert.Equal(matchingId, Assert.Single(await query.ToArrayAsync(Ct)));
                    await using var command = query.CreateDbCommand();
                    command.CommandText = "EXPLAIN (FORMAT JSON) " + command.CommandText;
                    var plan = Assert.IsType<string>(await command.ExecuteScalarAsync(Ct));
                    Assert.Contains($"\"Index Name\": \"{IndexName(index)}\"", plan, StringComparison.Ordinal);
                    Assert.DoesNotContain("\"Node Type\": \"Seq Scan\"", plan, StringComparison.Ordinal);
                }
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        });
    }

    private async Task<(Guid DefinitionId, Guid MatchingId, (string Index, FormRecordCondition Condition)[] Conditions)> SeedFormAsync(Guid publisher, int count)
    {
        var common = FormDashboardScenario.Choice("Habitual", "Common");
        var rare = FormDashboardScenario.Choice("Especial", "Rare");
        var choice = FormDashboardScenario.Field("choice", "Opción", "Choice", [common, rare]);
        var amount = FormDashboardScenario.Field("decimal", "Monto", "Amount");
        var date = FormDashboardScenario.Field("date", "Fecha", "Date");
        var flag = FormDashboardScenario.Field("boolean", "Confirmó", "Confirmed");
        var definitionId = await FormDashboardScenario.FormAsync(factory, publisher, [choice, amount, date, flag], Ct);
        var submittedAt = factory.Clock.GetUtcNow().UtcDateTime;
        var distinctDate = new DateOnly(2026, 11, 1);
        var ids = await FormDashboardScenario.AddAsync(factory, definitionId,
            Enumerable.Range(0, count).Select(index => new FormDashboardRecord(publisher, submittedAt, [
                new(choice, Choice: index == 0 ? rare.ChoiceId : common.ChoiceId),
                new(amount, Number: index == 0 ? 1_000m : index % 100),
                new(date, Date: index == 0 ? distinctDate : distinctDate.AddDays(-(index % 30 + 1))),
                new(flag, Flag: index == 0),
            ])).ToArray(), Ct);

        return (definitionId, ids[0], [
            ("Choice", new(choice.FieldId, "in", [rare.ChoiceId.ToString("D")])),
            ("Decimal", new(amount.FieldId, "gte", ["900"])),
            ("Date", new(date.FieldId, "gte", ["2026-11-01"])),
            ("Boolean", new(flag.FieldId, "in", ["true"])),
        ]);
    }

    private static string IndexName(string suffix) => "IX_BusinessFormRecordValues_" + suffix;

    private static Task<string[]> ReadIndexesAsync(ApplicationDbContext db) => db.Database.SqlQueryRaw<string>("""
        SELECT indexdef AS "Value" FROM pg_indexes
        WHERE tablename = 'BusinessFormRecordValues'
            AND indexname IN ('IX_BusinessFormRecordValues_Choice', 'IX_BusinessFormRecordValues_Decimal',
                'IX_BusinessFormRecordValues_Date', 'IX_BusinessFormRecordValues_Boolean',
                'IX_BusinessFormRecordValues_DefinitionId_FieldId')
        """).ToArrayAsync(Ct);
}
