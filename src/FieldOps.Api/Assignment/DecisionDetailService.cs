using FieldOps.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FieldOps.Api.Assignment;

// Bir atama kararını (başlık, adaylar, elenenler) sayfada göstermek için okur.
// SADECE OKUR: veritabanında hiçbir şeyi değiştirmez. Karar yoksa null döner.
// Konumlar veritabanında ST_X/ST_Y ile değil, Point olarak çekilip C# tarafında okunur (sütun geography tipinde).
public sealed class DecisionDetailService
{
    private readonly AppDbContext _db;

    public DecisionDetailService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<DecisionDetail?> GetAsync(long decisionId, CancellationToken cancellationToken)
    {
        var header = await _db.AssignmentDecisions
            .AsNoTracking()
            .Where(d => d.Id == decisionId)
            .Select(d => new
            {
                d.Id,
                d.DecidedAt,
                d.Urgency,
                d.WeightSet,
                d.JobId,
                d.Job.TrackingCode,
                FaultTypeName = d.Job.FaultType.Name,
                JobStatus = d.Job.Status,
                JobInitialUrgency = d.Job.InitialUrgency,
                JobCreatedAt = d.Job.CreatedAt,
                JobLocation = d.Job.Location
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (header is null)
        {
            return null;
        }

        var rows = await _db.AssignmentDecisionCandidates
            .AsNoTracking()
            .Where(c => c.DecisionId == decisionId)
            .Select(c => new
            {
                c.TeamId,
                TeamName = c.Team.Name,
                TeamLocation = c.Team.Location,
                c.DistanceKm,
                c.EliminationReason,
                c.DistanceScore,
                c.WorkloadScore,
                c.SkillScore,
                c.ResponseScore,
                c.TotalScore,
                c.Rank
            })
            .ToListAsync(cancellationToken);

        var candidates = rows
            .Where(r => r.EliminationReason is null)
            .OrderBy(r => r.Rank)
            .Select(r => new DecisionCandidateRow(
                r.Rank!.Value,
                r.TeamId,
                r.TeamName,
                r.DistanceKm,
                r.DistanceScore!.Value,
                r.WorkloadScore!.Value,
                r.SkillScore!.Value,
                r.ResponseScore!.Value,
                r.TotalScore!.Value,
                r.TeamLocation.Y,
                r.TeamLocation.X))
            .ToList();

        var eliminated = rows
            .Where(r => r.EliminationReason is not null)
            .OrderBy(r => r.EliminationReason!.Value)
            .ThenBy(r => r.DistanceKm)
            .ThenBy(r => r.TeamId)
            .Select(r => new DecisionEliminatedRow(
                r.TeamId,
                r.TeamName,
                r.DistanceKm,
                r.EliminationReason!.Value.ToString(),
                r.TeamLocation.Y,
                r.TeamLocation.X))
            .ToList();

        return new DecisionDetail(
            header.Id,
            header.DecidedAt,
            header.Urgency.ToString(),
            header.WeightSet.ToString(),
            header.JobId,
            header.TrackingCode,
            header.FaultTypeName,
            header.JobStatus.ToString(),
            header.JobInitialUrgency.ToString(),
            header.JobCreatedAt,
            header.JobLocation.Y,
            header.JobLocation.X,
            candidates,
            eliminated);
    }
}