using FieldOps.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FieldOps.Api.Assignment;

// Bir atama kararını (başlık, adaylar, elenenler) sayfada göstermek için okur.
// SADECE OKUR: veritabanında hiçbir şeyi değiştirmez. Karar yoksa null döner.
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
                JobInitialUrgency = d.Job.InitialUrgency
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

        // Adaylar: sıra 1 en üstte. Veritabanı kısıtı adaylarda notların ve sıranın dolu olduğunu garanti eder.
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
                r.TotalScore!.Value))
            .ToList();

        // Elenenler: eleme kurallarının çalışma sırasına (enum sırası), sonra yakından uzağa, sonra ekip numarasına göre.
        var eliminated = rows
            .Where(r => r.EliminationReason is not null)
            .OrderBy(r => r.EliminationReason!.Value)
            .ThenBy(r => r.DistanceKm)
            .ThenBy(r => r.TeamId)
            .Select(r => new DecisionEliminatedRow(
                r.TeamId,
                r.TeamName,
                r.DistanceKm,
                r.EliminationReason!.Value.ToString()))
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
            candidates,
            eliminated);
    }
}