using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using FieldOps.Api.Domain;
using FieldOps.Api.Reports;
using FieldOps.Api.Tests.Database;
using FieldOps.Api.Tests.Reports;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace FieldOps.Api.Tests.Pages;

// /Operator sayfasındaki "Ekip öner" düğmesi ve işleyicisi.
[Collection("Database")]
[Trait("Category", "Integration")]
public class OperatorRecommendButtonTests : IAsyncLifetime
{
    private readonly PostgisFixture _fixture;
    private readonly FieldOpsApiFactory _factory;

    public OperatorRecommendButtonTests(PostgisFixture fixture)
    {
        _fixture = fixture;
        _factory = new FieldOpsApiFactory(fixture.ConnectionString);
    }

    public Task InitializeAsync() => _fixture.ResetAsync();

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<long> CreateJobAsync(int faultTypeId, string description)
    {
        var client = _factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/reports", new
        {
            faultTypeId,
            latitude = 39.7767,
            longitude = 30.5206,
            description
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<CreateReportResponse>();

        await using var db = _fixture.CreateDbContext();
        return await db.Jobs.Where(j => j.TrackingCode == body!.TrackingCode).Select(j => j.Id).SingleAsync();
    }

    // Test için işin durumunu doğrudan değiştirir (ör. "Yolda").
    private async Task SetStatusAsync(long id, JobStatus status)
    {
        var name = status.ToString();
        await using var db = _fixture.CreateDbContext();
        await db.Database.ExecuteSqlAsync($"UPDATE jobs SET status = {name} WHERE id = {id}");
    }

    private static async Task<HttpResponseMessage> PostRecommendAsync(HttpClient client, long id)
    {
        var token = await PageTestHelper.GetFormTokenAsync(client, "/Operator");
        return await client.PostAsync(
            "/Operator?handler=Recommend",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["id"] = id.ToString(),
                ["status"] = "",
                ["__RequestVerificationToken"] = token
            }));
    }

    private async Task AssertNoDecisionsAsync()
    {
        await using var db = _fixture.CreateDbContext();
        Assert.Equal(0, await db.AssignmentDecisions.CountAsync());
    }

    [Fact]
    public async Task Get_ShowsTheRecommendButtonOnlyForQueuedJobs()
    {
        await CreateJobAsync(5, "Lamp is out");              // Kuyrukta
        var onRoute = await CreateJobAsync(4, "Pothole");
        await SetStatusAsync(onRoute, JobStatus.OnRoute);    // Yolda
        var client = await PageTestHelper.CreateLoggedInClientAsync(_factory, _fixture, "op1", UserRole.Operator);

        var html = await PageTestHelper.ReadHtmlAsync(await client.GetAsync("/Operator"));

        Assert.Single(Regex.Matches(html, "handler=Recommend"));
        Assert.Contains("Ekip öner", html);
    }

    [Fact]
    public async Task Recommend_QueuedJob_WritesADecision_AndRedirectsToTheDecisionPage()
    {
        var jobId = await CreateJobAsync(5, "Lamp is out");
        var client = await PageTestHelper.CreateLoggedInClientAsync(_factory, _fixture, "op1", UserRole.Operator);

        var response = await PostRecommendAsync(client, jobId);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        Assert.Contains("/Recommendation", location);
        Assert.Contains("decisionId=", location);

        // Karar yazıldı (hiç ekip yok: aday yok, ama karar yine de kaydedilir); iş değişmedi
        await using (var db = _fixture.CreateDbContext())
        {
            var decision = await db.AssignmentDecisions.SingleAsync();
            Assert.Equal(jobId, decision.JobId);
            Assert.Equal(JobStatus.Queued, (await db.Jobs.SingleAsync(j => j.Id == jobId)).Status);
        }

        // Yönlendirilen sayfa açılıyor
        var pageResponse = await client.GetAsync(response.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, pageResponse.StatusCode);
        var html = await PageTestHelper.ReadHtmlAsync(pageResponse);
        Assert.Contains("Aday ekip yok", html);
    }

    [Fact]
    public async Task Recommend_JobNotInQueue_ShowsAnErrorAndWritesNoDecision()
    {
        var jobId = await CreateJobAsync(4, "Pothole");
        await SetStatusAsync(jobId, JobStatus.OnRoute);
        var client = await PageTestHelper.CreateLoggedInClientAsync(_factory, _fixture, "op1", UserRole.Operator);

        var response = await PostRecommendAsync(client, jobId);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.DoesNotContain("/Recommendation", response.Headers.Location!.ToString());

        var html = await PageTestHelper.ReadHtmlAsync(await client.GetAsync("/Operator"));
        Assert.Contains("kuyrukta olmadığı için ekip önerilemez", html);
        await AssertNoDecisionsAsync();
    }

    [Fact]
    public async Task Recommend_UnknownJob_ShowsNotFound_AndWritesNoDecision()
    {
        var client = await PageTestHelper.CreateLoggedInClientAsync(_factory, _fixture, "op1", UserRole.Operator);

        var response = await PostRecommendAsync(client, 999_999);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var html = await PageTestHelper.ReadHtmlAsync(await client.GetAsync("/Operator"));
        Assert.Contains("İş bulunamadı", html);
        await AssertNoDecisionsAsync();
    }

    [Fact]
    public async Task Recommend_WithoutLogin_RedirectsToLogin_AndWritesNoDecision()
    {
        var jobId = await CreateJobAsync(5, "Lamp is out");
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.PostAsync(
            "/Operator?handler=Recommend",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["id"] = jobId.ToString() }));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Login", response.Headers.Location!.ToString());
        await AssertNoDecisionsAsync();
    }
}