using System.Net;
using System.Net.Http;
using System.Text;
using Vocabula.Cloud;

namespace Vocabula.Tests;

/// <summary>
/// The Trados Cloud client (TDD 13, #17) against a stand-in for the sign-in service and the API: the token kept and
/// reused, a refused token renewed once, the service's refusals turned into codes, and the account settings.
/// </summary>
public sealed class CloudClientTests
{
    private const string Auth = "https://auth.test/oauth/token";

    private static CloudAccount Account()
    {
        var account = new CloudAccount { TenantId = "tenant-1", ClientId = "client-1", ApiHost = "https://api.test" };
        account.SetSecret("secret-1");
        return account;
    }

    private static (TradosCloudClient Client, Stand Stand, int[] Saves) Make(CloudAccount account, Func<HttpRequestMessage, int, HttpResponseMessage> api)
    {
        var stand = new Stand(api);
        var saves = new int[1];
        var client = new TradosCloudClient(account, () => saves[0]++, new HttpClient(stand)) { AuthAddress = Auth };
        return (client, stand, saves);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task The_token_is_asked_for_once_and_kept_encrypted()
    {
        var account = Account();
        var (client, stand, saves) = Make(account, (_, _) => Json(HttpStatusCode.OK, "{\"items\":[],\"itemCount\":0}"));
        await client.GetAsync("termbases", TestContext.Current.CancellationToken);
        await client.GetAsync("projects", TestContext.Current.CancellationToken);
        Assert.Equal(1, stand.SignIns);
        Assert.Equal(2, stand.Calls.Count);
        Assert.Equal(1, saves[0]);
        Assert.StartsWith("dpapi:", account.Token);
        Assert.Equal("token-1", account.GetToken());
        Assert.Equal("client-1", account.TokenClient);
        Assert.True(account.TokenExpiresUtc > DateTime.UtcNow.AddHours(23));
    }

    [Fact]
    public async Task Requests_carry_the_token_and_the_account()
    {
        var (client, stand, _) = Make(Account(), (_, _) => Json(HttpStatusCode.OK, "{}"));
        await client.GetAsync("termbases?top=1", TestContext.Current.CancellationToken);
        var call = stand.Calls.Single();
        Assert.Equal("https://api.test/public-api/v1/termbases?top=1", call.Uri);
        Assert.Equal("Bearer token-1", call.Authorization);
        Assert.Equal("tenant-1", call.Tenant);
    }

    [Fact]
    public async Task A_token_kept_from_before_is_used_without_signing_in()
    {
        var account = Account();
        account.SetToken("kept");
        account.TokenClient = "client-1";
        account.TokenExpiresUtc = DateTime.UtcNow.AddHours(5);
        var (client, stand, _) = Make(account, (_, _) => Json(HttpStatusCode.OK, "{}"));
        await client.GetAsync("termbases", TestContext.Current.CancellationToken);
        Assert.Equal(0, stand.SignIns);
        Assert.Equal("Bearer kept", stand.Calls.Single().Authorization);
    }

    [Fact]
    public async Task A_token_for_another_client_or_near_its_end_is_not_used()
    {
        var account = Account();
        account.SetToken("old");
        account.TokenClient = "client-0";
        account.TokenExpiresUtc = DateTime.UtcNow.AddHours(5);
        var (client, stand, _) = Make(account, (_, _) => Json(HttpStatusCode.OK, "{}"));
        await client.GetAsync("termbases", TestContext.Current.CancellationToken);
        Assert.Equal(1, stand.SignIns);

        account.TokenExpiresUtc = DateTime.UtcNow.AddMinutes(3);
        await client.GetAsync("termbases", TestContext.Current.CancellationToken);
        Assert.Equal(2, stand.SignIns);
    }

    [Fact]
    public async Task A_refused_token_is_renewed_once()
    {
        var (client, stand, _) = Make(Account(), (_, n) => n == 0 ? Json(HttpStatusCode.Unauthorized, "{}") : Json(HttpStatusCode.OK, "{\"ok\":true}"));
        var answer = await client.GetAsync("termbases", TestContext.Current.CancellationToken);
        Assert.Equal(2, stand.SignIns);
        Assert.True(answer?["ok"]?.GetValue<bool>());
    }

    [Fact]
    public async Task Refused_twice_means_the_account_id_is_wrong()
    {
        var (client, stand, _) = Make(Account(), (_, _) => Json(HttpStatusCode.Unauthorized, "{\"message\":\"Unauthorized tenant\"}"));
        var ex = await Assert.ThrowsAsync<CloudException>(() => client.GetAsync("termbases", TestContext.Current.CancellationToken));
        Assert.Equal(CloudProblem.WrongAccount, ex.Failure.Problem);
        Assert.Equal("Unauthorized tenant", ex.Failure.Values.Single());
        Assert.Equal(2, stand.SignIns);
    }

    [Fact]
    public async Task A_refusal_keeps_the_message_details_code_and_trace_id()
    {
        var (client, _, _) = Make(Account(), (_, _) =>
        {
            var response = Json(HttpStatusCode.Forbidden, "{\"errorCode\":\"forbidden\",\"message\":\"Not allowed\",\"details\":[{\"name\":\"termbase\",\"code\":\"noAccess\",\"value\":\"tb1\"}]}");
            response.Headers.Add("X-LC-TraceId", "trace-9");
            return response;
        });
        var ex = await Assert.ThrowsAsync<CloudException>(() => client.GetAsync("termbases/tb1", TestContext.Current.CancellationToken));
        Assert.Equal(CloudProblem.NotAllowed, ex.Failure.Problem);
        Assert.Equal("Not allowed termbase: noAccess (tb1)", ex.Failure.Values.Single());
        Assert.Equal("forbidden", ex.Failure.ErrorCode);
        Assert.Equal("trace-9", ex.Failure.TraceId);
        Assert.Equal(403, ex.Failure.Status);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, CloudProblem.NotFound, 1)]
    [InlineData(HttpStatusCode.BadRequest, CloudProblem.Refused, 2)]
    [InlineData(HttpStatusCode.InternalServerError, CloudProblem.Refused, 2)]
    public async Task Each_refusal_has_its_code(HttpStatusCode status, CloudProblem problem, int values)
    {
        var (client, _, _) = Make(Account(), (_, _) => Json(status, "not json"));
        var ex = await Assert.ThrowsAsync<CloudException>(() => client.GetAsync("termbases", TestContext.Current.CancellationToken));
        Assert.Equal(problem, ex.Failure.Problem);
        Assert.Equal(values, ex.Failure.Values.Length);
    }

    [Fact]
    public async Task The_rate_limit_is_waited_for_once()
    {
        var (client, stand, _) = Make(Account(), (_, n) =>
        {
            if (n > 0) return Json(HttpStatusCode.OK, "{}");
            var response = Json((HttpStatusCode)429, "{}");
            response.Headers.Add("X-RateLimit-Reset", DateTimeOffset.UtcNow.AddSeconds(-5).ToString("R"));
            return response;
        });
        await client.GetAsync("termbases", TestContext.Current.CancellationToken);
        Assert.Equal(2, stand.Calls.Count);
    }

    [Fact]
    public async Task Sign_in_refused_says_so_with_the_reason()
    {
        var stand = new Stand((_, _) => Json(HttpStatusCode.OK, "{}")) { SignIn = () => Json(HttpStatusCode.Unauthorized, "{\"error\":\"access_denied\",\"error_description\":\"Unauthorized\"}") };
        var client = new TradosCloudClient(Account(), null, new HttpClient(stand)) { AuthAddress = Auth };
        var ex = await Assert.ThrowsAsync<CloudException>(() => client.GetAsync("termbases", TestContext.Current.CancellationToken));
        Assert.Equal(CloudProblem.SignInRefused, ex.Failure.Problem);
        Assert.Equal("Unauthorized", ex.Failure.Values.Single());
        Assert.Empty(stand.Calls);
    }

    [Fact]
    public async Task An_account_without_credentials_is_not_set_up()
    {
        var (client, stand, _) = Make(new CloudAccount { ApiHost = "https://api.test" }, (_, _) => Json(HttpStatusCode.OK, "{}"));
        var ex = await Assert.ThrowsAsync<CloudException>(() => client.GetAsync("termbases", TestContext.Current.CancellationToken));
        Assert.Equal(CloudProblem.NotSetUp, ex.Failure.Problem);
        Assert.Equal(0, stand.SignIns);
    }

    [Fact]
    public async Task Test_the_connection_reports_the_user_account_and_counts()
    {
        var (client, _, _) = Make(Account(), (request, _) => request.RequestUri!.AbsolutePath switch
        {
            "/public-api/v1/users/me" => Json(HttpStatusCode.OK, "{\"name\":\"Service user\",\"location\":{\"name\":\"Root\"}}"),
            "/public-api/v1/termbases" => Json(HttpStatusCode.OK, "{\"items\":[{\"id\":\"a\"}],\"itemCount\":12}"),
            "/public-api/v1/projects" => Json(HttpStatusCode.OK, "{\"items\":[{\"id\":\"b\"}]}"),
            "/public-api/v1/accounts" => Json(HttpStatusCode.OK, "{\"items\":[{\"id\":\"tenant-1\",\"name\":\"ACME &amp; Co\"}]}"),
            _ => Json(HttpStatusCode.NotFound, "{}"),
        });
        var found = await client.TestAsync(TestContext.Current.CancellationToken);
        Assert.Equal(new CloudConnection("Service user", "Root", "ACME & Co", "tenant-1", 12, 1), found);
    }

    [Fact]
    public void Regions_are_read_from_the_region_service()
    {
        var regions = TradosCloudClient.ParseRegions("{\"regions\":[{\"regionCode\":\"us\",\"name\":\"US\",\"location\":\"US (Virginia)\",\"endpoints\":{\"apiEndpoint\":\"api.us.cloud.trados.com\",\"uiEndpoint\":\"us.cloud.trados.com\"}},{\"regionCode\":\"x\"}]}");
        var us = Assert.Single(regions);
        Assert.Equal(new CloudRegion("us", "US", "US (Virginia)", "api.us.cloud.trados.com", "us.cloud.trados.com"), us);
        Assert.Equal(TradosCloudClient.KnownRegions, TradosCloudClient.ParseRegions("not json"));
        Assert.Equal(TradosCloudClient.KnownRegions, TradosCloudClient.ParseRegions("{\"regions\":[]}"));
    }

    [Fact]
    public void A_new_secret_forgets_the_token_and_the_same_one_keeps_it()
    {
        var account = Account();
        account.SetToken("t");
        account.TokenClient = "client-1";
        account.SetSecret("secret-1");
        Assert.Equal("t", account.GetToken());
        account.SetSecret("secret-2");
        Assert.Equal("", account.GetToken());
        Assert.Equal("", account.TokenClient);
        Assert.Equal("secret-2", account.GetSecret());
        Assert.StartsWith("dpapi:", account.ClientSecret);
        account.SetSecret(null);
        Assert.False(account.IsConfigured);
    }

    [Fact]
    public void Accounts_are_found_by_id_name_or_account_id_and_the_default_is_ready()
    {
        var first = Account();
        first.Name = "ACME production";
        var second = Account();
        second.TenantId = "tenant-2";
        var unready = new CloudAccount { Name = "Unready" };
        var settings = new CloudSettings { Accounts = [unready, first, second], DefaultAccountId = unready.Id };
        Assert.Same(first, settings.Default);
        Assert.Same(first, settings.Find("acme PRODUCTION"));
        Assert.Same(second, settings.Find("tenant-2"));
        Assert.Same(second, settings.Find(second.Id));
        Assert.Null(settings.Find("Unready"));
        settings.DefaultAccountId = second.Id;
        Assert.Same(second, settings.Find(null));

        var copy = settings.Clone();
        Assert.Equal(3, copy.Accounts.Count);
        Assert.Equal(first.ClientSecret, copy.Accounts[1].ClientSecret);
        Assert.Equal("secret-1", copy.Accounts[1].GetSecret());
    }

    /// <summary>The sign-in service and the API: sign-ins counted, API calls recorded and answered by the script.</summary>
    private sealed class Stand(Func<HttpRequestMessage, int, HttpResponseMessage> api) : HttpMessageHandler
    {
        public sealed record Call(string Uri, string? Authorization, string? Tenant);

        public List<Call> Calls { get; } = [];
        public int SignIns { get; private set; }
        public Func<HttpResponseMessage>? SignIn { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (request.RequestUri!.ToString() == Auth)
            {
                SignIns++;
                return Task.FromResult(SignIn?.Invoke() ?? Json(HttpStatusCode.OK, $"{{\"access_token\":\"token-{SignIns}\",\"expires_in\":86400}}"));
            }
            var n = Calls.Count;
            Calls.Add(new Call(request.RequestUri.ToString(), request.Headers.Authorization?.ToString(),
                request.Headers.TryGetValues("X-LC-Tenant", out var t) ? t.Single() : null));
            return Task.FromResult(api(request, n));
        }
    }
}
