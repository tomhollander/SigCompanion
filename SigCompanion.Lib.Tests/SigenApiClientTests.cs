using System.Net;
using SigCompanion.Lib.EnergyPrices;
using SigCompanion.Lib.Sigen;
using SigCompanion.Lib.Sigen.Models;

namespace SigCompanion.Lib.Tests;

public sealed class SigenApiClientTests
{
    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task ApiFailureIsReportedBeforeDeserializingData(HttpStatusCode status)
    {
        using var http = CreateHttpClient(status, """{"code":1234,"msg":"Station unavailable","data":{}}""");
        var client = CreateAuthorizedClient(http);

        var exception = await Assert.ThrowsAsync<SigenApiException>(() => client.GetSystemListAsync());

        Assert.Equal(1234, exception.Code);
        Assert.Contains("1234", exception.Message);
        Assert.Contains("Station unavailable", exception.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.FailedDependency)]
    public async Task RateLimitRetainsSpecificExceptionAndApiMessage(HttpStatusCode status)
    {
        using var http = CreateHttpClient(status, """{"code":1201,"msg":"Too many requests","data":{}}""");
        var client = CreateAuthorizedClient(http);

        var exception = await Assert.ThrowsAsync<SigenRateLimitException>(() => client.GetSystemListAsync());

        Assert.Contains("Too many requests", exception.Message);
    }

    [Fact]
    public async Task NormalizedDataEndpointAlsoRejectsFailedResult()
    {
        using var http = CreateHttpClient(HttpStatusCode.OK, """{"code":42,"msg":"Not available","data":{}}""");
        var client = CreateAuthorizedClient(http);

        var exception = await Assert.ThrowsAsync<SigenApiException>(() => client.GetSystemEnergyFlowAsync("system"));

        Assert.Equal(42, exception.Code);
        Assert.Contains("Not available", exception.Message);
    }

    [Fact]
    public async Task SuccessReturnsEnvelope()
    {
        using var http = CreateHttpClient(HttpStatusCode.OK, """{"code":0,"msg":"success","data":"systems"}""");
        var client = CreateAuthorizedClient(http);

        var result = await client.GetSystemListAsync();

        Assert.Equal(0, result.Code);
        Assert.Equal("systems", result.Data);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"code\":null}")]
    [InlineData("{\"code\":\"0\"}")]
    [InlineData("[]")]
    public async Task SuccessHttpResponseRequiresValidResultCode(string body)
    {
        using var http = CreateHttpClient(HttpStatusCode.OK, body);
        var client = CreateAuthorizedClient(http);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetSystemListAsync());

        Assert.Contains("result code", exception.Message);
    }

    [Theory]
    [InlineData("not JSON")]
    [InlineData("[]")]
    [InlineData("{\"code\":0,\"msg\":\"Unavailable\"}")]
    public async Task HttpFailureWithoutFailedApiCodePreservesHttpStatus(string body)
    {
        using var http = CreateHttpClient(HttpStatusCode.ServiceUnavailable, body);
        var client = CreateAuthorizedClient(http);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetSystemListAsync());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, exception.StatusCode);
        if (body.Contains("Unavailable"))
        {
            Assert.Contains("Unavailable", exception.Message);
        }
    }

    [Fact]
    public async Task EnergyPriceStationFailureUsesCentralizedResultCheck()
    {
        using var http = CreateHttpClient(HttpStatusCode.OK, """{"code":42,"msg":"Station unavailable","data":{}}""");
        var client = CreateAuthorizedClient(http);
        var provider = new SigenergyEnergyPriceProvider(new SigenUiApi(new SigenCachedApiClient(client)));

        var exception = await Assert.ThrowsAsync<SigenApiException>(() => provider.GetPricesAsync());

        Assert.Equal(42, exception.Code);
        Assert.Contains("Station unavailable", exception.Message);
    }

    [Fact]
    public async Task FailureWithoutMessageStillReportsCode()
    {
        using var http = CreateHttpClient(HttpStatusCode.OK, """{"code":42,"data":null}""");
        var client = CreateAuthorizedClient(http);

        var exception = await Assert.ThrowsAsync<SigenApiException>(() => client.GetSystemListAsync());

        Assert.Equal(42, exception.Code);
        Assert.Contains("42", exception.Message);
    }

    [Fact]
    public async Task SuccessfulLoginStillReturnsCredentials()
    {
        using var http = CreateHttpClient(HttpStatusCode.OK, """{"code":0,"data":{"accessToken":"new-token"}}""");
        var client = new SigenApiClient(http);
        client.SetLoginCredentials("user", "password");

        var credentials = await client.LoginAsync();

        Assert.Equal("new-token", credentials.AccessToken);
        Assert.Same(credentials, client.GetCredentials());
    }

    [Fact]
    public async Task LoginFailureReportsApiCodeAndMessage()
    {
        using var http = CreateHttpClient(HttpStatusCode.OK, """{"code":12,"msg":"Service unavailable","data":{}}""");
        var client = new SigenApiClient(http);
        client.SetLoginCredentials("user", "password");

        var exception = await Assert.ThrowsAsync<SigenApiException>(() => client.LoginAsync());

        Assert.Equal(12, exception.Code);
        Assert.Contains("Service unavailable", exception.Message);
    }

    [Theory]
    [InlineData("msg", "authentication failed")]
    [InlineData("message", "User account is locked")]
    public async Task LoginAuthenticationFailureRetainsSpecificException(string field, string message)
    {
        using var http = CreateHttpClient(HttpStatusCode.OK, $"{{\"code\":1,\"{field}\":\"{message}\",\"data\":{{}}}}");
        var client = new SigenApiClient(http);
        client.SetLoginCredentials("user", "password");

        var exception = await Assert.ThrowsAsync<SigenAuthenticationException>(() => client.LoginAsync());

        Assert.Contains(message, exception.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.FailedDependency)]
    [InlineData(HttpStatusCode.OK)]
    public async Task InvalidTokenReauthenticatesAndRetriesOriginalRequest(HttpStatusCode status)
    {
        var requests = new List<(HttpMethod Method, string PathAndQuery, string? Token)>();
        using var http = new HttpClient(new CallbackHandler(request =>
        {
            requests.Add((request.Method, request.RequestUri!.PathAndQuery, request.Headers.Authorization?.Parameter));
            return requests.Count switch
            {
                1 => Json(status, """{"code":2090,"msg":"token invalid or expired","data":null}"""),
                2 => Json(HttpStatusCode.OK, """{"code":0,"data":{"accessToken":"new-token"}}"""),
                3 => Json(HttpStatusCode.OK, """{"code":0,"data":"history"}"""),
                _ => throw new InvalidOperationException("Unexpected request."),
            };
        }));
        var client = CreateAuthorizedClient(http);
        client.SetLoginCredentials("user", "password");

        var result = await client.GetSystemDayHistoryAsync("system", "Day", new DateOnly(2026, 12, 21));

        Assert.Equal("history", result.Data);
        Assert.Equal(3, requests.Count);
        Assert.Equal((HttpMethod.Get, "/openapi/systems/system/history?level=Day&date=2026-12-21", "test-token"), requests[0]);
        Assert.Equal((HttpMethod.Post, "/openapi/auth/login/password", null), requests[1]);
        Assert.Equal((requests[0].Method, requests[0].PathAndQuery, "new-token"), requests[2]);
        Assert.Equal("new-token", client.GetCredentials()!.AccessToken);
    }

    [Fact]
    public async Task InvalidTokenAfterRetryIsReportedWithoutAnotherLogin()
    {
        var count = 0;
        using var http = new HttpClient(new CallbackHandler(_ => ++count switch
        {
            1 or 3 => Json(HttpStatusCode.FailedDependency, """{"code":2090,"msg":"token invalid or expired","data":null}"""),
            2 => Json(HttpStatusCode.OK, """{"code":0,"data":{"accessToken":"new-token"}}"""),
            _ => throw new InvalidOperationException("Unexpected request."),
        }));
        var client = CreateAuthorizedClient(http);
        client.SetLoginCredentials("user", "password");

        var exception = await Assert.ThrowsAsync<SigenApiException>(() => client.GetSystemListAsync());

        Assert.Equal(2090, exception.Code);
        Assert.Contains("token invalid or expired", exception.Message);
        Assert.Equal(3, count);
    }

    [Fact]
    public async Task FailedReauthenticationIsReportedWithoutRetryingRequest()
    {
        var count = 0;
        using var http = new HttpClient(new CallbackHandler(_ => ++count switch
        {
            1 => Json(HttpStatusCode.FailedDependency, """{"code":2090,"msg":"token invalid or expired","data":null}"""),
            2 => Json(HttpStatusCode.OK, """{"code":1,"msg":"authentication failed","data":null}"""),
            _ => throw new InvalidOperationException("Unexpected request."),
        }));
        var client = CreateAuthorizedClient(http);
        client.SetLoginCredentials("user", "password");

        var exception = await Assert.ThrowsAsync<SigenAuthenticationException>(() => client.GetSystemListAsync());

        Assert.Contains("authentication failed", exception.Message);
        Assert.Equal(2, count);
    }

    [Fact]
    public async Task InvalidTokenWithoutLoginCredentialsReportsMissingCredentials()
    {
        var count = 0;
        using var http = new HttpClient(new CallbackHandler(_ =>
        {
            count++;
            return Json(HttpStatusCode.FailedDependency, """{"code":2090,"msg":"token invalid or expired","data":null}""");
        }));
        var client = CreateAuthorizedClient(http);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetSystemListAsync());

        Assert.Contains("Login credentials are not set", exception.Message);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task OtherFailedDependencyDoesNotTriggerReauthentication()
    {
        var count = 0;
        using var http = new HttpClient(new CallbackHandler(_ =>
        {
            count++;
            return Json(HttpStatusCode.FailedDependency, """{"code":42,"msg":"Other failure","data":null}""");
        }));
        var client = CreateAuthorizedClient(http);
        client.SetLoginCredentials("user", "password");

        var exception = await Assert.ThrowsAsync<SigenApiException>(() => client.GetSystemListAsync());

        Assert.Equal(42, exception.Code);
        Assert.Contains("Other failure", exception.Message);
        Assert.Equal(1, count);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task ExistingHttpAuthenticationRetryStillWorks(HttpStatusCode status)
    {
        var count = 0;
        using var http = new HttpClient(new CallbackHandler(_ => ++count switch
        {
            1 => Json(status, "{}"),
            2 => Json(HttpStatusCode.OK, """{"code":0,"data":{"accessToken":"new-token"}}"""),
            3 => Json(HttpStatusCode.OK, """{"code":0,"data":"systems"}"""),
            _ => throw new InvalidOperationException("Unexpected request."),
        }));
        var client = CreateAuthorizedClient(http);
        client.SetLoginCredentials("user", "password");

        var result = await client.GetSystemListAsync();

        Assert.Equal("systems", result.Data);
        Assert.Equal(3, count);
    }

    private static SigenApiClient CreateAuthorizedClient(HttpClient http)
    {
        var client = new SigenApiClient(http);
        client.SetCredentials(new SigenCredentials { AccessToken = "test-token" });
        return client;
    }

    private static HttpClient CreateHttpClient(HttpStatusCode status, string body) =>
        new(new ResponseHandler(status, body));

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body) };

    private sealed class CallbackHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    private sealed class ResponseHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }
}
