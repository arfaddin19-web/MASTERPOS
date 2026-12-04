using System.Net;
using MasterPOS.PrintAgent.Core;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

/// <summary>
/// The agent CLIENT against the REAL server (PRINT-AGENT-PROTOCOL §13.1):
/// everything the tray app depends on — camelCase DTO shapes, header
/// attachment, status-code → <see cref="ApiOutcome"/> mapping — is pinned
/// against the live controller rather than a mock, so a contract change on
/// EITHER side breaks this test instead of a shop's printer.
///
/// Seeds follow the PrintAgentTests rule: born `Leased`+expired (the
/// OnPrem-leg fixture drainer would steal Pending rows); mode-pinned Cloud
/// hosts for everything that serves leases.
/// </summary>
[Collection(ApiCollection.Name)]
public class PrintAgentWireTests : IDisposable
{
    private readonly ApiTestFixture _fixture;
    private readonly string _tag;
    private readonly string _marker;
    private readonly string _agentLabel;
    private readonly List<string> _deviceIds = [];

    public PrintAgentWireTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
        _tag = Guid.NewGuid().ToString("N")[..8];
        _marker = $"ZZwire{_tag}";
        _agentLabel = $"ZZ wire {_tag}";
    }

    // ------------------------------------------------------------- helpers

    private AgentConfig NewConfig(WebApplicationFactory<Program> host, string? token = null) => new()
    {
        // TestServer's fixed origin (the handler dispatches every request
        // in-memory regardless of host) — but the client builds ABSOLUTE
        // URIs, so this must be a well-formed origin.
        ServerUrl = "http://localhost",
        Token = token ?? string.Empty,
        DeviceId = NewDeviceId(),
        AgentName = _agentLabel,
        WaitSeconds = 1,
    };

    private string NewDeviceId()
    {
        var id = Guid.NewGuid().ToString();
        _deviceIds.Add(id);
        return id;
    }

    private async Task<string> MintCodeAsync()
    {
        var response = await _fixture.AdminClient.PostJsonAsync(
            "/api/print/agent/enroll-codes",
            new { branchId = _fixture.BranchId, name = _agentLabel });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.ReadAsAsync<MintResponse>()).Code;
    }

    private async Task<Guid> SeedExpiredLeaseAsync(string printer)
    {
        var id = Guid.NewGuid();
        var until = DateTime.UtcNow.AddMinutes(-5);
        var owner = Guid.NewGuid();
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO PrintJobs
                (Id, CompanyId, BranchId, Printer, DocName, Text, Copies, Cut,
                 Status, ConsecutiveFailures, CreatedAtUtc, LeasedBy, LeasedUntilUtc)
            VALUES
                ({id}, {_fixture.CompanyId}, {_fixture.BranchId}, {printer},
                 { $"ZZ wire doc {_tag}" }, { $"{_marker}-{id:N}" }, 1, 0,
                 'Leased', 0, {DateTime.UtcNow.AddMinutes(-10)}, {owner}, {until})
            """);
        return id;
    }

    // -------------------------------------------------------------- tests

    [Fact]
    public async Task Real_client_enrolls_polls_and_acks_against_the_real_server()
    {
        using var host = _fixture.CreateModeHost("Cloud");
        var deviceId = NewDeviceId();

        // ---- enrollment: anonymous exchange, real wire ----
        var preAuth = NewConfig(host, token: null);
        preAuth.DeviceId = deviceId;
        var enrollClient = new PrintAgentApiClient(preAuth, host.CreateClient());
        var code = await MintCodeAsync();

        var enrolled = await enrollClient.EnrollAsync(code, _agentLabel, CancellationToken.None);
        Assert.True(enrolled.Ok, $"enroll failed: {enrolled.Outcome} {enrolled.Message}");
        Assert.Equal(_fixture.CompanyId, enrolled.Value!.CompanyId);
        Assert.Equal(_fixture.BranchId, enrolled.Value.BranchId);
        Assert.False(string.IsNullOrWhiteSpace(enrolled.Value.Token));

        // ---- authenticated calls carry the token + device header ----
        var config = NewConfig(host, enrolled.Value.Token);
        config.DeviceId = deviceId;
        var client = new PrintAgentApiClient(config, host.CreateClient());

        var printer = $"ZZ Wire Printer {_tag}";
        var jobId = await SeedExpiredLeaseAsync(printer);

        var poll = await client.PollAsync(new[] { printer }, 0, "wire-test", CancellationToken.None);
        Assert.True(poll.Ok, $"poll failed: {poll.Outcome} {poll.Message}");
        var job = Assert.Single(poll.Value!);
        // Round-trip of every field the engine acts on — a camelCase drift
        // on either side shows up right here.
        Assert.Equal(jobId, job.Id);
        Assert.Equal(printer, job.Printer);
        Assert.Equal($"{_marker}-{jobId:N}", job.Text);
        Assert.True(job.LeaseExpiresAtUtc > DateTime.UtcNow);

        var ack = await client.AckAsync(job.Id, "Success", null, CancellationToken.None);
        Assert.True(ack.Ok, $"ack failed: {ack.Outcome} {ack.Message}");

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var row = await db.PrintJobs.SingleAsync(j => j.Id == jobId);
            Assert.Equal(Domain.Printing.PrintJobStatus.Success, row.Status);
        }

        // Terminal rows never come back.
        var again = await client.PollAsync(new[] { printer }, 0, "wire-test", CancellationToken.None);
        Assert.True(again.Ok);
        Assert.Empty(again.Value!);

        // ---- revocation: 401 "revoked" maps to the fatal outcome ----
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var binding = await db.DeviceBindings.SingleAsync(
                b => b.DeviceId == deviceId && !b.IsDeleted);
            binding.IsDeleted = true;
            await db.SaveChangesAsync();
        }

        var revoked = await client.PollAsync(new[] { printer }, 0, "wire-test", CancellationToken.None);
        Assert.Equal(ApiOutcome.Revoked, revoked.Outcome);
        Assert.Contains("revoked", revoked.Message!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Real_client_maps_localqueue_conflict_and_bad_codes()
    {
        // 409 → LocalQueueConflict: an agent pointed at a LocalQueue
        // install must stop with that state, not retry forever (§8).
        using var onPrem = _fixture.CreateModeHost("OnPrem");
        var deviceId = NewDeviceId();
        var preAuth = NewConfig(onPrem, token: null);
        preAuth.DeviceId = deviceId;
        var code = await MintCodeAsync();
        var enrolled = await new PrintAgentApiClient(preAuth, onPrem.CreateClient())
            .EnrollAsync(code, _agentLabel, CancellationToken.None);
        Assert.True(enrolled.Ok, enrolled.Message);

        var config = NewConfig(onPrem, enrolled.Value!.Token);
        config.DeviceId = deviceId;
        var conflict = await new PrintAgentApiClient(config, onPrem.CreateClient())
            .PollAsync(Array.Empty<string>(), 0, "wire-test", CancellationToken.None);
        Assert.Equal(ApiOutcome.LocalQueueConflict, conflict.Outcome);

        // 401 on a bad code → Unauthorized (NOT Revoked: the uniform code
        // message never says "revoked", which is what keeps the two apart).
        using var cloud = _fixture.CreateModeHost("Cloud");
        var badCode = await new PrintAgentApiClient(NewConfig(cloud), cloud.CreateClient())
            .EnrollAsync($"ZZZZZ-ZZZZZ-ZZZZZ-ZZZZZ-ZZZZZ-{_tag}", _agentLabel, CancellationToken.None);
        Assert.Equal(ApiOutcome.Unauthorized, badCode.Outcome);
    }

    // ------------------------------------------------------------- cleanup

    public void Dispose()
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();

        db.Database.ExecuteSqlInterpolated(
            $"DELETE FROM PrintJobs WHERE Text LIKE {_marker + '%'}");
        foreach (var deviceId in _deviceIds)
            db.Database.ExecuteSqlInterpolated(
                $"DELETE FROM Masters.DeviceBindings WHERE DeviceId = {deviceId}");
        db.Database.ExecuteSqlInterpolated(
            $"DELETE FROM [Print].[PrintAgentEnrollments] WHERE Name = {_agentLabel}");
    }

    private sealed record MintResponse(string Code, DateTime ExpiresAtUtc, Guid BranchId, string Name);
}
