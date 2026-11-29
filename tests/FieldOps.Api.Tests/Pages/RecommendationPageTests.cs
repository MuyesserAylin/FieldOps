using System.Net;
using FieldOps.Api.Assignment;
using FieldOps.Api.Domain;
using FieldOps.Api.Tests.Auth;
using FieldOps.Api.Tests.Database;
using FieldOps.Api.Tests.Reports;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace FieldOps.Api.Tests.Pages;

// /Recommendation sayfası: karar günlüğündeki bir kararı gösterir. Sadece okur.
[Collection("Database")]
[Trait("Category", "Integration")]
public class RecommendationPageTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 11, 15, 9, 0, 0, TimeSpan.Zero);

    private readonly PostgisFixture _fixture;
    private readonly FieldOpsApiFactory _factory;      // demo modu KAPALI
    private readonly FieldOpsApiFactory _demoFactory;  // demo modu AÇIK

    public RecommendationPageTests(PostgisFixture fixture)
    {
        _fixture = fixture;
        _factory = new FieldOpsApiFactory(fixture.ConnectionString);
        _demoFactory = new FieldOpsApiFactory(fixture.ConnectionString, demoLocationRefresh: true);
    }

    public Task InitializeAsync() => _fixture.ResetAsync();

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _demoFactory.DisposeAsync();
    }

    // ---------- Veri kurma ----------

    private async Task<int> SaveTeamAsync(string name)
    {
        await using var db = _fixture.CreateDbContext();
        var team = new Team(name, new Point(30.5206, 39.7767) { SRID = 4326 }, Now);
        db.Teams.Add(team);
        await db.SaveChangesAsync();
        return team.Id;
    }

    // Sokak lambası işi (başlangıç aciliyeti Düşük); karardan 45 dakika önce açılmış.
    private async Task<long> SaveJobAsync()
    {
        await using var db = _fixture.CreateDbContext();
        var faultType = await db.FaultTypes.SingleAsync(f => f.Name == "Street light failure");
        var job = new Job(
            faultType,
            new Point(32.8597, 39.9334) { SRID = 4326 },
            "Page test",
            Guid.NewGuid().ToString("N")[..16],
            Now.AddMinutes(-45));
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        return job.Id;
    }

    private async Task<long> SaveDecisionAsync(
        long jobId, Urgency urgency, WeightSet weightSet, Action<AssignmentDecision>? fill = null)
    {
        await using var db = _fixture.CreateDbContext();
        var decision = new AssignmentDecision(jobId, urgency, weightSet, Now);
        fill?.Invoke(decision);
        db.AssignmentDecisions.Add(decision);
        await db.SaveChangesAsync();
        return decision.Id;
    }

    // İki aday (sıra 1 ve 2) ve iki elenen ekip içeren, Orta aciliyetli (işin başlangıcı Düşük) bir karar.
    // Toplam puanlar ve mesafeler yuvarlama belirsizliği olmasın diye tam ondalıklı seçildi.
    private async Task<long> SaveFullDecisionAsync(
        double alphaWorkload = 100, double alphaResponse = 100, bool staleElimination = false)
    {
        var jobId = await SaveJobAsync();
        var alpha = await SaveTeamAsync("Alpha Team");
        var beta = await SaveTeamAsync("Beta Team");
        var gamma = await SaveTeamAsync("Gamma Team");
        var delta = await SaveTeamAsync("Delta Team");

        return await SaveDecisionAsync(jobId, Urgency.Medium, WeightSet.Normal, d =>
        {
            d.AddCandidate(alpha, 1.0, new ScoreBreakdown(75, alphaWorkload, 66.7, alphaResponse, 86.0), rank: 1);
            d.AddCandidate(beta, 3.0, new ScoreBreakdown(25, 100, 100, 100, 73.5), rank: 2);
            d.AddEliminated(gamma, 9.0, staleElimination ? EliminationReason.StaleLocation : EliminationReason.TooFar);
            d.AddEliminated(delta, 1.5, EliminationReason.MissingSkill);
        });
    }

    private Task<HttpClient> LoginAsOperatorAsync(FieldOpsApiFactory factory)
        => PageTestHelper.CreateLoggedInClientAsync(factory, _fixture, "user1", UserRole.Operator);

    private static async Task<string> GetHtmlAsync(HttpClient client, long decisionId)
        => await PageTestHelper.ReadHtmlAsync(await client.GetAsync($"/Recommendation?decisionId={decisionId}"));

    // ---------- Yetki ve bulunamayan karar ----------

    [Fact]
    public async Task Get_WithoutLogin_RedirectsToLogin()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/Recommendation?decisionId=1");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Login", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Get_TeamAccountsCannotSignInToTheWebPages_SoTheyNeverReachThisPage()
    {
        var decisionId = await SaveFullDecisionAsync();
        await AuthTestHelper.AddUserAsync(_fixture, "team1", UserRole.Team);
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var token = await PageTestHelper.GetFormTokenAsync(client, "/Login");

        // Ekip hesabıyla giriş reddedilir: yönlendirme yok, giriş sayfası tekrar gösterilir
        var login = await client.PostAsync("/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Input.Username"] = "team1",
            ["Input.Password"] = AuthTestHelper.FakePassword,
            ["__RequestVerificationToken"] = token
        }));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        // Giriş yapılamadığı için karar sayfası kapalı kalır
        var response = await client.GetAsync($"/Recommendation?decisionId={decisionId}");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Login", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Get_UnknownDecision_ReturnsNotFound()
    {
        var client = await LoginAsOperatorAsync(_factory);

        var response = await client.GetAsync("/Recommendation?decisionId=999999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- İçerik ----------

    [Fact]
    public async Task Get_ShowsTheRecommendedTeam_TheCandidateTable_AndTheEliminatedWithTheirReasons()
    {
        var decisionId = await SaveFullDecisionAsync();
        var client = await LoginAsOperatorAsync(_factory);

        var html = await GetHtmlAsync(client, decisionId);

        // Önerilen ekip, puan ve mesafe (Türkçe virgülle)
        Assert.Contains("class=\"recommend-box\"", html);
        Assert.Contains("Önerilen ekip: <strong>Alpha Team</strong>", html);
        Assert.Contains("86,0", html);
        Assert.Contains("1,0 km", html);

        // Adaylar ve elenenler
        Assert.Contains("<h2>Adaylar (2)", html);
        Assert.Contains("Beta Team", html);
        Assert.Contains("73,5", html);
        Assert.Contains("<h2>Elenen ekipler (2)", html);
        Assert.Contains("Gamma Team", html);
        Assert.Contains("Çok uzak", html);
        Assert.Contains("Delta Team", html);
        Assert.Contains("İşin istediği becerisi yok", html);
        Assert.DoesNotContain("Aday ekip yok", html);

        // Karar bilgisi
        Assert.Contains($"Karar #{decisionId}", html);
        Assert.Contains("Normal (orta ve düşük işler)", html);
        Assert.Contains("Bu bir öneridir", html);
    }

    [Fact]
    public async Task Get_CarriesTheMapData_JobLocationAndTheDistanceLimit()
    {
        var decisionId = await SaveFullDecisionAsync();
        var client = await LoginAsOperatorAsync(_factory);

        var html = await GetHtmlAsync(client, decisionId);

        Assert.Contains("id=\"map\"", html);
        Assert.Contains("\"lat\":39.9334", html);   // işin konumu
        Assert.Contains("\"lon\":32.8597", html);
        Assert.Contains("\"limitKm\":8", html);     // Orta işte mesafe sınırı: 20 km x %40
        Assert.Contains("Mesafe sınırı (8,0 km)", html);
    }

    [Fact]
    public async Task Get_WhenTheUrgencyRoseWhileWaiting_ExplainsWhy()
    {
        // İş Düşük başlamış, karar Orta ile verilmiş, iş karardan 45 dk önce açılmış
        var decisionId = await SaveFullDecisionAsync();
        var client = await LoginAsOperatorAsync(_factory);

        var html = await GetHtmlAsync(client, decisionId);

        Assert.Contains("işin başlangıç aciliyeti: Düşük", html);
        Assert.Contains("İş kuyrukta 45 dk bekledi", html);
    }

    [Fact]
    public async Task Get_WhenTheUrgencyDidNotChange_DoesNotExplainWaiting()
    {
        var jobId = await SaveJobAsync(); // başlangıç Düşük
        var team = await SaveTeamAsync("Alpha Team");
        var decisionId = await SaveDecisionAsync(jobId, Urgency.Low, WeightSet.Normal, d =>
            d.AddCandidate(team, 1.0, new ScoreBreakdown(75, 100, 66.7, 100, 86.0), rank: 1));
        var client = await LoginAsOperatorAsync(_factory);

        var html = await GetHtmlAsync(client, decisionId);

        Assert.DoesNotContain("İş kuyrukta", html);
        Assert.DoesNotContain("işin başlangıç aciliyeti", html);
    }

    [Fact]
    public async Task Get_WithNoCandidates_ShowsTheNoCandidateMessage_AndTheEliminatedTeams()
    {
        var jobId = await SaveJobAsync();
        var gas = await SaveTeamAsync("Gas Only Team");
        var decisionId = await SaveDecisionAsync(jobId, Urgency.Low, WeightSet.Normal, d =>
            d.AddEliminated(gas, 2.0, EliminationReason.MissingSkill));
        var client = await LoginAsOperatorAsync(_factory);

        var html = await GetHtmlAsync(client, decisionId);

        Assert.Contains("Aday ekip yok", html);
        Assert.DoesNotContain("class=\"recommend-box\"", html);
        // Başlığa bakıyoruz: "Adaylar (" metni sayfadaki JavaScript yorumunda da geçiyor.
        Assert.DoesNotContain("<h2>Adaylar (", html);
        Assert.Contains("Gas Only Team", html);
    }

    [Fact]
    public async Task Get_SaysWhyTheScoreDifferenceComesOnlyFromDistanceAndSkill_WhenWorkloadAndResponseAreFlat()
    {
        var decisionId = await SaveFullDecisionAsync(alphaWorkload: 100, alphaResponse: 100);
        var client = await LoginAsOperatorAsync(_factory);

        var html = await GetHtmlAsync(client, decisionId);

        Assert.Contains("iş yükü ve geçmiş cevap notu 100", html);
    }

    [Fact]
    public async Task Get_DoesNotSayThat_WhenWorkloadIsNotFlat()
    {
        var decisionId = await SaveFullDecisionAsync(alphaWorkload: 60, alphaResponse: 100);
        var client = await LoginAsOperatorAsync(_factory);

        var html = await GetHtmlAsync(client, decisionId);

        Assert.DoesNotContain("iş yükü ve geçmiş cevap notu 100", html);
    }

    // ---------- Demo ipucu ----------

    [Fact]
    public async Task Get_InDemoMode_WithStaleEliminations_ShowsTheRefreshHint()
    {
        var decisionId = await SaveFullDecisionAsync(staleElimination: true);
        var client = await LoginAsOperatorAsync(_demoFactory);

        var html = await GetHtmlAsync(client, decisionId);

        Assert.Contains("konumu eski olduğu için elendi", html);
        Assert.Contains("Konumları yenile (demo)", html);
    }

    [Fact]
    public async Task Get_WhenDemoModeIsOff_ShowsNoRefreshHint()
    {
        var decisionId = await SaveFullDecisionAsync(staleElimination: true);
        var client = await LoginAsOperatorAsync(_factory);

        var html = await GetHtmlAsync(client, decisionId);

        Assert.DoesNotContain("Konumları yenile (demo)", html);
    }

    // ---------- Sadece okur ----------

    [Fact]
    public async Task Get_IsReadOnly_OpeningThePageTwiceWritesNoNewDecision()
    {
        var decisionId = await SaveFullDecisionAsync();
        var client = await LoginAsOperatorAsync(_factory);

        await GetHtmlAsync(client, decisionId);
        await GetHtmlAsync(client, decisionId);

        await using var db = _fixture.CreateDbContext();
        Assert.Equal(1, await db.AssignmentDecisions.CountAsync());
    }
}