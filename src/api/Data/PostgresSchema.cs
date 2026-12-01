using System.Data;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Microsoft.EntityFrameworkCore.Storage;

namespace EmCoreInventory.Api.Data;

public static class PostgresSchema
{
    public const int CurrentVersion = 3;
    private const string VersionsTable = "schema_versions";
    private const string CatalogSchema = "pg_catalog";

    internal static void ConfigureModel(ModelBuilder model)
    {
        model.Entity<SchemaVersion>(entity =>
        {
            entity.ToTable(VersionsTable);
            entity.HasKey(row => row.Version);
            entity.Property(row => row.Version).HasColumnName("version").ValueGeneratedNever();
        });
        model.Entity<CatalogTable>(entity =>
        {
            entity.HasNoKey().ToView("pg_tables", CatalogSchema);
            entity.Property(row => row.Schema).HasColumnName("schemaname").HasColumnType("name");
            entity.Property(row => row.Name).HasColumnName("tablename").HasColumnType("name");
        });
        model.HasDbFunction(() => HashSchema(default!, default))
            .HasName("hashtextextended").HasSchema(CatalogSchema);
        model.HasDbFunction(() => AcquireBootstrapLock(default))
            .HasTranslation(arguments =>
            {
                // PostgreSQL returns void from the lock function. Cast it to a readable result.
                var text = new StringTypeMapping("text", DbType.String);
                var takeLock = new SqlFunctionExpression(CatalogSchema, "pg_advisory_xact_lock", arguments,
                    nullable: false, argumentsPropagateNullability: [false], typeof(string),
                    new StringTypeMapping("void", DbType.String));
                return new SqlUnaryExpression(ExpressionType.Convert, takeLock, typeof(string), text);
            });
    }

    private static long HashSchema(string schema, long seed) => throw new NotSupportedException();
    private static string AcquireBootstrapLock(long key) => throw new NotSupportedException();

    private static void LockBootstrap(InventoryDbContext db)
    {
        // The catalog row is present even before the application schema exists.
        var schema = db.Schema;
        db.Set<CatalogTable>().Where(row => row.Schema == CatalogSchema && row.Name == "pg_class")
            .Select(_ => AcquireBootstrapLock(HashSchema(schema, 0))).Single();
    }

    private static IReadOnlyList<MigrationOperation> GetCreateOperations(InventoryDbContext db)
    {
        var model = db.GetService<IDesignTimeModel>().Model;
        return db.GetService<IMigrationsModelDiffer>().GetDifferences(null, model.GetRelationalModel());
    }

    // Concurrent first reads may share the company lock. Serialize initial DDL
    // and recheck the version after the first initializer commits its seeds.
    public static bool Apply(InventoryDbContext db)
    {
        RequireTransaction(db);
        var targetVersion = db.IsIdentity ? CurrentVersion : 1;
        var version = ReadVersion(db);
        if (version == targetVersion) return false;

        LockBootstrap(db);
        version = ReadVersion(db);
        if (version == targetVersion) return false;
        if (db.IsIdentity && version is 1 or 2)
        {
            if (version == 1) MigrateEntraTables(db);
            ExecuteDdl(db, $"ALTER TABLE {Quote(db.Schema)}.services ADD COLUMN onboarding text");
            db.Set<SchemaVersion>().Add(new SchemaVersion { Version = CurrentVersion });
            db.SaveChanges();
            return false;
        }
        if (version is not null)
            throw new InvalidOperationException($"Unsupported PostgreSQL schema version {version} in {db.Schema}.");

        CreateSchema(db, targetVersion);
        return true;
    }

    private static void MigrateEntraTables(InventoryDbContext db)
    {
        static bool IsEntraTable(string table) => table is "entra_accounts" or "entra_flows";
        var operations = GetCreateOperations(db).Where(operation => operation switch
        {
            CreateTableOperation table => IsEntraTable(table.Name),
            CreateIndexOperation index => IsEntraTable(index.Table),
            _ => false
        }).ToArray();
        ApplyOperations(db, operations);
    }

    private static void ApplyOperations(InventoryDbContext db, IReadOnlyList<MigrationOperation> operations)
    {
        var model = db.GetService<IDesignTimeModel>().Model;
        foreach (var command in db.GetService<IMigrationsSqlGenerator>().Generate(operations, model))
            ExecuteDdl(db, command.CommandText);
    }

    private static void CreateSchema(InventoryDbContext db, int version)
    {
        var schema = Quote(db.Schema);
        ExecuteDdl(db, $"CREATE SCHEMA IF NOT EXISTS {schema}");
        var operations = GetCreateOperations(db).Where(operation => operation is not EnsureSchemaOperation).ToArray();
        ApplyOperations(db, operations);

        // Expression indexes enforce case-insensitive uniqueness.
        ExecuteDdl(db, $"CREATE UNIQUE INDEX ux_medication_tags_name_ci ON {schema}.medication_tags (lower(name))");
        ExecuteDdl(db, $"CREATE UNIQUE INDEX ux_medication_classes_name_ci ON {schema}.medication_classes (lower(name))");
        ExecuteDdl(db, $"""
            CREATE UNIQUE INDEX ux_drug_definitions_label_ci ON {schema}.drug_definitions
            (lower(name), concentration_value, amount_unit, concentration_basis, max_amount, form)
            """);
        if (db.IsIdentity)
            ExecuteDdl(db, $"CREATE UNIQUE INDEX ux_users_username_ci ON {schema}.users (lower(username))");

        db.Set<SchemaVersion>().Add(new SchemaVersion { Version = version });
        db.SaveChanges();
    }

    internal static void PurgePrimaryInventory(InventoryDbContext db)
    {
        var tables = db.Model.GetEntityTypes()
            .Where(entity => entity.ClrType != typeof(InventorySeed)
                && entity.ClrType != typeof(SchemaVersion)
                && !InventoryDbContext.IdentityEntityTypes.Contains(entity.ClrType))
            .Select(entity => entity.GetTableName())
            .OfType<string>()
            .Select(table => $"{Quote(db.Schema)}.{Quote(table)}")
            .Distinct()
            .Order(StringComparer.Ordinal);
        ExecuteDdl(db, $"TRUNCATE TABLE {string.Join(", ", tables)} RESTART IDENTITY");
    }

    internal static void DropCompany(InventoryDbContext db, string schema) =>
        ExecuteDdl(db, $"DROP SCHEMA IF EXISTS {Quote(schema)} CASCADE");

    private static int? ReadVersion(InventoryDbContext db)
    {
        var schema = db.Schema;
        if (!db.Set<CatalogTable>().Any(row => row.Schema == schema && row.Name == VersionsTable)) return null;

        return db.Set<SchemaVersion>().Max(row => (int?)row.Version)
            ?? throw new InvalidOperationException($"PostgreSQL schema {db.Schema} has an empty version table.");
    }

    private static void ExecuteDdl(InventoryDbContext db, string sql)
    {
        var transaction = RequireTransaction(db);
        using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static IDbContextTransaction RequireTransaction(InventoryDbContext db) =>
        db.Database.CurrentTransaction ?? throw new InvalidOperationException("Schema operations require a transaction.");

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

    private sealed class SchemaVersion
    {
        public int Version { get; init; }
    }

    private sealed class CatalogTable
    {
        public string Schema { get; init; } = "";
        public string Name { get; init; } = "";
    }
}
