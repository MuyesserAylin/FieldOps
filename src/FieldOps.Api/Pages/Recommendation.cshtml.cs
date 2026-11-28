using FieldOps.Api.Assignment;
using FieldOps.Api.Domain;
using FieldOps.Api.Teams;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FieldOps.Api.Pages;

// Bir atama kararının sayfası: önerilen ekip, adayların notları, elenenler ve nedenleri.
// SADECE OKUR: sayfayı yenilemek yeni karar yazmaz (kararı "Ekip öner" düğmesi yazar).
[Authorize(
    AuthenticationSchemes = CookieAuthenticationDefaults.AuthenticationScheme,
    Roles = nameof(UserRole.Operator) + "," + nameof(UserRole.Admin))]
public class RecommendationModel : PageModel
{
    private readonly DecisionDetailService _decisions;
    private readonly DemoLocationRefresher _refresher;

    public RecommendationModel(DecisionDetailService decisions, DemoLocationRefresher refresher)
    {
        _decisions = decisions;
        _refresher = refresher;
    }

    public DecisionDetail Detail { get; private set; } = null!;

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
        return Page();
    }
}