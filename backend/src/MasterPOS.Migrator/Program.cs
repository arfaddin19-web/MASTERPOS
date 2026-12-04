using System.Text;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

// MasterPOS.Migrator — prepares a SQL Server database for MasterPOS using
// nothing but the .NET runtime this exe was published with (no dotnet-ef
// CLI needed on the client). installer\MasterPOS.iss runs this once, right
// after the API files are copied and before provisioning starts the API.
//
// Two very different jobs are handled here, and mixing them up breaks one
// or the other:
//
//   1. FRESH database (doesn't exist yet, or contains no tables).
//      The committed migration history (InitialCreate from Aug 28 through
//      the Sept 11 rebaseline) can NOT build a working schema from zero:
//      the Sept 11 "rebaseline" was never completed as real DDL, so e.g.
//      Inventory.OpeningStock is created in its old shape (ProductId/
//      Quantity/UnitCost/AsOfDate) while every later model expects the
//      modern voucher shape (OpeningDate/Status/VoucherNumber/...). The
//      AddFiscalYear raw SQL then dies on "Invalid column name
//      'OpeningDate'" on ANY clean install (dev/live databases only work
//      because they contain the rebuilt tables from before this chain).
//      For a fresh database we therefore SKIP the historical migrations
//      entirely: build the whole current schema from the EF model with
//      EnsureCreatedAsync(), then record every migration id as applied so
//      future `Migrate` runs are no-ops and future migrations apply cleanly.
//
//   2. EXISTING database (tables already present).
//      Standard incremental MigrateAsync() path. Dev/live are already up
//      to date, so this is normally a no-op print.

var connectionString = args.Length > 0 ? args[0]
    : Environment.GetEnvironmentVariable("MASTERPOS_CONNECTION_STRING")
    ?? throw new InvalidOperationException(
        "Pass the connection string as the first argument, or set the " +
        "MASTERPOS_CONNECTION_STRING environment variable.");

Console.WriteLine("MasterPOS.Migrator - checking the database schema...");

var optionsBuilder = new DbContextOptionsBuilder<MasterPosDbContext>();
optionsBuilder.UseSqlServer(connectionString);

using var db = new MasterPosDbContext(optionsBuilder.Options);

try
{
    var allMigrations = db.Database.GetMigrations().ToList();

    var creator = db.GetService<IRelationalDatabaseCreator>();
    bool dbExists = creator.Exists();

    List<string>? pending = null;
    int tableCount = -1;
    if (dbExists)
    {
        pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
        tableCount = await db.Database
            .SqlQueryRaw<int>(
                "SELECT COUNT(*) AS [Value] FROM INFORMATION_SCHEMA.TABLES " +
                "WHERE TABLE_TYPE = 'BASE TABLE' AND TABLE_NAME <> '__EFMigrationsHistory'")
            .SingleAsync();

        // SQL Express ships with AUTO_CLOSE ON: the database shuts down and
        // closes its files whenever the last connection drops, so every next
        // connection pays a 100-200ms file-reopen stall. That makes POS actions
        // (add item, close bill, print enqueue) feel laggy whenever the box has
        // been idle for a moment. Pin if OFF on every client DB so the latency
        // never comes back; AUTO_SHRINK OFF avoids pointless file churn too.
        await db.Database.ExecuteSqlRawAsync(
            "ALTER DATABASE CURRENT SET AUTO_CLOSE OFF; " +
            "ALTER DATABASE CURRENT SET AUTO_SHRINK OFF;");
    }

    if (pending is not null && pending.Count == 0)
    {
        Console.WriteLine("Database is already up to date - nothing to do.");
        return 0;
    }

    if (pending is null || tableCount == 0)
    {
        // Fresh database (missing entirely, or present but with no tables).
        // Skip the broken historical chain and build the complete schema
        // straight from the current EF model.
        Console.WriteLine("Fresh database - creating the full schema from the current model (historical migrations skipped)...");
        await db.Database.EnsureCreatedAsync();

        await db.Database.ExecuteSqlRawAsync(
            "IF OBJECT_ID(N'dbo.__EFMigrationsHistory') IS NULL " +
            "BEGIN " +
            "  CREATE TABLE [dbo].[__EFMigrationsHistory] (" +
            "    [MigrationId] nvarchar(150) NOT NULL, " +
            "    [ProductVersion] nvarchar(32) NOT NULL, " +
            "    CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])); " +
            "END;");

        var sql = new StringBuilder(
            "INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion) VALUES ");
        sql.AppendJoin(", ",
            allMigrations.Select(m =>
                $"('{m.Replace("'", "''")}', '8.0.11')"));
        await db.Database.ExecuteSqlRawAsync(sql.ToString());

        Console.WriteLine($"Done - fresh schema baseline created; {allMigrations.Count} migration(s) recorded as applied.");
        return 0;
    }

    Console.WriteLine($"Applying {pending.Count} pending migration(s): {string.Join(", ", pending)}");
    await db.Database.MigrateAsync();
    Console.WriteLine("Done - schema is up to date.");
    return 0;
}
catch (Exception ex)
{
    // A clear, one-line cause on the console (and in the installer's log)
    // beats a raw .NET stack trace when this fails on-site - most failures
    // here are "SQL Server isn't reachable yet" or "the connection string
    // is wrong", not a real bug.
    Console.Error.WriteLine($"Migration failed: {ex.Message}");
    return 1;
}