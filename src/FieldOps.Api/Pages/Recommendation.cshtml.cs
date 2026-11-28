using System.Text.Json;
using FieldOps.Api.Assignment;
using FieldOps.Api.Domain;
using FieldOps.Api.Teams;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace FieldOps.Api.Pages;

[Authorize(
    AuthenticationSchemes = CookieAuthenticationDefaults.AuthenticationScheme,
    Roles = nameof(UserRole.Operator) + "," + nameof(UserRole.Admin))]
public class RecommendationModel : PageModel
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly DecisionDetailService _decisions;
    private readonly DemoLocationRefresher _refresher;
    private readonly AssignmentSettings _settings;

    public RecommendationModel(
        DecisionDetailService decisions,
        DemoLocationRefresher refresher,
        IOptions<AssignmentSettings> settings)
    {
        _decisions = decisions;
        _refresher = refresher;
        _settings = settings.Value;
    }

    public DecisionDetail Detail { get; private set; } = null!;

    public double? DistanceLimitKm { get; private set; }


    // Bekleme yükseltmesinin kuralını sayfada açıklamak için (ayardan okunur)
    public int EscalationMinutes => _settings.UrgencyEscalationMinutes;

    public string MapJson { get; private set; } = "{}";

    public int StaleCount => Detail.Eliminated.Count(e => e.Reason == "StaleLocation");

    public bool ShowDemoHint => _refresher.IsEnabled && StaleCount > 0;

    public async Task<IActionResult> OnGetAsync(long decisionId, CancellationToken cancellationToken)
    {
        var detail = await _decisions.GetAsync(decisionId, cancellationToken);
        if (detail is null)
        {
            return NotFound();
        }

        Detail = detail;

        if (Enum.TryParse<Urgency>(detail.DecisionUrgency, out var urgency) && Enum.IsDefined(urgency))
        {
            DistanceLimitKm = _settings.GetDistanceLimitKm(urgency);
        }

        MapJson = JsonSerializer.Serialize(
            new
            {
                job = new { lat = detail.JobLatitude, lon = detail.JobLongitude, label = $"İş #{detail.JobId}" },
                limitKm = DistanceLimitKm,
                area = new
                {
                    minLat = ServiceArea.MinLatitude,
                    maxLat = ServiceArea.MaxLatitude,
                    minLon = ServiceArea.MinLongitude,
                    maxLon = ServiceArea.MaxLongitude
                },
                candidates = detail.Candidates.Select(c => new
                {
                    rank = c.Rank,
                    name = c.TeamName,
                    lat = c.Latitude,
                    lon = c.Longitude,
                    total = c.TotalScore,
                    distanceKm = c.DistanceKm
                }),
                eliminated = detail.Eliminated.Select(e => new
                {
                    name = e.TeamName,
                    reason = EliminationReasonLabels.Get(e.Reason),
                    lat = e.Latitude,
                    lon = e.Longitude
                })
            },
            JsonOptions);

        return Page();
    }
}