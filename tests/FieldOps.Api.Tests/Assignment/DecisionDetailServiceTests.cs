using FieldOps.Api.Assignment;
using FieldOps.Api.Domain;
using FieldOps.Api.Tests.Database;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace FieldOps.Api.Tests.Assignment;

[Collection("Database")]
[Trait("Category", "Integration")]
public class DecisionDetailServiceTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 11, 15, 9, 0, 0, TimeSpan.Zero);

    private readonly PostgisFixture _fixture;

    public DecisionDetailServiceTests(PostgisFixture fixture)
    {
        _fixture = fixture;
    }

    public Task InitializeAsync() => _fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<int> SaveTeamAsync(string name)
    {
        await using var db = _fixture.CreateDbContext();
        var team = new Team(name, new Point(30.5206, 39.7767) { SRID = 4326 }, Now);
        db.Teams.Add(team);
        await db.SaveChangesAsync();
        return team.Id;
    }

    private async Task<(long Id, string TrackingCode)> SaveJobAsync()
    {
        await using var db = _fixture.CreateDbContext();
        var faultType = await db.FaultTypes.SingleAsync(f => f.Name == "Street light failure");
        var trackingCode = Guid.NewGuid().ToString("N")[..16];
        var job = new Job(faultType, new Point(32.8597, 39.9334) { SRID = 4326 }, "Detail test", trackingCode, Now);
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        return (job.Id, trackingCode);
    }

    private async Task<long> SaveDecisionAsync(long jobId, Action<AssignmentDecision>? fill = null)
    {
        await using var db = _fixture.CreateDbContext();
        var decision = new AssignmentDecision(jobId, Urgency.Medium, WeightSet.Normal, Now);
        fill?.Invoke(decision);
        db.AssignmentDecisions.Add(decision);
        await db.SaveChangesAsync();
        return decision.Id;
    }

    private async Task<DecisionDetail?> GetAsync(long decisionId)
    {
        await using var db = _fixture.CreateDbContext();
        return await new DecisionDetailService(db).GetAsync(decisionId, CancellationToken.None);
    }

    [Fact]
    public async Task MissingDecision_ReturnsNull()
    {
        Assert.Null(await GetAsync(999_999));
    }

    [Fact]
    public async Task Header_CarriesJobAndDecisionInfo_AndKeepsBothUrgenciesApart()
    {
        var (jobId, trackingCode) = await SaveJobAsync();
        var decisionId = await SaveDecisionAsync(jobId);

        var detail = await GetAsync(decisionId);

        Assert.NotNull(detail);
        Assert.Equal(decisionId, detail.DecisionId);
        Assert.Equal(Now, detail.DecidedAt);
        Assert.Equal("Medium", detail.DecisionUrgency);
        Assert.Equal("Normal", detail.WeightSet);
        Assert.Equal(jobId, detail.JobId);
        Assert.Equal(trackingCode, detail.TrackingCode);
        Assert.Equal("Street light failure", detail.FaultType);
        Assert.Equal("Queued", detail.JobStatus);
        Assert.Equal("Low", detail.JobInitialUrgency);
    }

    [Fact]
    public async Task Candidates_AreOrderedByRank_WithNamesAndScores()
    {
        var (jobId, _) = await SaveJobAsync();
        var second = await SaveTeamAsync("Second Team");
        var first = await SaveTeamAsync("First Team");
        var decisionId = await SaveDecisionAsync(jobId, d =>
        {
            // Bilerek sırasız ekliyoruz: sıralamayı servis yapmalı
            d.AddCandidate(second, 3.0, new ScoreBreakdown(25, 100, 100, 100, 73.75), rank: 2);
            d.AddCandidate(first, 1.0, new ScoreBreakdown(75, 100, 66.67, 100, 86.25), rank: 1);
        });

        var detail = await GetAsync(decisionId);

        Assert.Equal(new[] { 1, 2 }, detail!.Candidates.Select(c => c.Rank).ToArray());
        var top = detail.Candidates[0];
        Assert.Equal(first, top.TeamId);
        Assert.Equal("First Team", top.TeamName);
        Assert.Equal(1.0, top.DistanceKm, 6);
        Assert.Equal(75.0, top.DistanceScore, 6);
        Assert.Equal(100.0, top.WorkloadScore, 6);
        Assert.Equal(66.67, top.SkillScore, 6);
        Assert.Equal(100.0, top.ResponseScore, 6);
        Assert.Equal(86.25, top.TotalScore, 6);
        Assert.Equal("Second Team", detail.Candidates[1].TeamName);
        Assert.Empty(detail.Eliminated);
    }

    [Fact]
    public async Task Eliminated_AreOrderedByRuleOrderThenDistance()
    {
        var (jobId, _) = await SaveJobAsync();
        var tooFarNear = await SaveTeamAsync("TooFar Near");
        var tooFarFar = await SaveTeamAsync("TooFar Far");
        var noSkill = await SaveTeamAsync("No Skill");
        var offShift = await SaveTeamAsync("Off Shift");
        var decisionId = await SaveDecisionAsync(jobId, d =>
        {
            d.AddEliminated(tooFarFar, 9.0, EliminationReason.TooFar);
            d.AddEliminated(offShift, 2.0, EliminationReason.NotOnShift);
            d.AddEliminated(tooFarNear, 5.0, EliminationReason.TooFar);
            d.AddEliminated(noSkill, 7.0, EliminationReason.MissingSkill);
        });

        var detail = await GetAsync(decisionId);

        Assert.Equal(
            new[] { "No Skill", "Off Shift", "TooFar Near", "TooFar Far" },
            detail!.Eliminated.Select(e => e.TeamName).ToArray());
        Assert.Equal(
            new[] { "MissingSkill", "NotOnShift", "TooFar", "TooFar" },
            detail.Eliminated.Select(e => e.Reason).ToArray());
        Assert.Equal(7.0, detail.Eliminated[0].DistanceKm, 6);
        Assert.Empty(detail.Candidates);
    }

    [Fact]
    public async Task DecisionWithNoRows_HasEmptyLists()
    {
        var (jobId, _) = await SaveJobAsync();
        var decisionId = await SaveDecisionAsync(jobId);

        var detail = await GetAsync(decisionId);

        Assert.Empty(detail!.Candidates);
        Assert.Empty(detail.Eliminated);
    }


    [Fact]
    public async Task Coordinates_AreCarriedForTheMap()
    {
        // İş (32.8597 boylam, 39.9334 enlem); ekipler (30.5206 boylam, 39.7767 enlem) konumunda kuruluyor.
        var (jobId, _) = await SaveJobAsync();
        var candidate = await SaveTeamAsync("Candidate");
        var eliminated = await SaveTeamAsync("Eliminated");
        var decisionId = await SaveDecisionAsync(jobId, d =>
        {
            d.AddCandidate(candidate, 1.0, new ScoreBreakdown(75, 100, 100, 100, 87.5), rank: 1);
            d.AddEliminated(eliminated, 6.0, EliminationReason.TooFar);
        });

        var detail = await GetAsync(decisionId);

        Assert.Equal(39.9334, detail!.JobLatitude, 6);
        Assert.Equal(32.8597, detail.JobLongitude, 6);

        var candidateRow = Assert.Single(detail.Candidates);
        Assert.Equal(39.7767, candidateRow.Latitude, 6);
        Assert.Equal(30.5206, candidateRow.Longitude, 6);

        var eliminatedRow = Assert.Single(detail.Eliminated);
        Assert.Equal(39.7767, eliminatedRow.Latitude, 6);
        Assert.Equal(30.5206, eliminatedRow.Longitude, 6);
    }
}