using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MasterPOS.Infrastructure.Persistence;

/// <summary>Design-time factory so `dotnet ef` can scaffold migrations
/// without an app host — the API resolves its connection string from config,
/// which doesn't exist at migration-scaffold time. Tooling-only: the runtime
/// always creates MasterPosDbContext from DI instead.</summary>
public class MasterPosDbContextFactory : IDesignTimeDbContextFactory<MasterPosDbContext>
{
    public MasterPosDbContext CreateDbContext(string[] args)
    {
        var connectionString = args.Length > 0
            ? args[0]
            : Environment.GetEnvironmentVariable("MASTERPOS_CONNECTION_STRING")
              ?? "Server=localhost\\SQLEXPRESS;Database=MasterPOS;Integrated Security=True;TrustServerCertificate=True;";

        var options = new DbContextOptionsBuilder<MasterPosDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        return new MasterPosDbContext(options);
    }
}