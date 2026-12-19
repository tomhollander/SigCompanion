using System.Net;
using SigCompanion.Models;
using SigCompanion.Services;
using SigCompanion.ViewModels;

namespace SigCompanion.Lib.Tests;

public sealed class SignedOutModeTests
{
    [Fact]
    public async Task ContinueWithoutCloudPersistsChoiceAndAllowsSettingsAndSignIn()
    {
        var path = Path.GetTempFileName();
        var handler = new StubHandler(_ => throw new InvalidOperationException("Unexpected cloud request."));
        using var http = new HttpClient(handler);
        var store = new AppSettingsStore(path);
        var viewModel = CreateViewModel(store, http);
        MainViewModel? restarted = null;
        try
        {
            Assert.True(viewModel.IsLoginPageVisible);
            await viewModel.ContinueWithoutCloudCommand.ExecuteAsync(null);

            Assert.True(viewModel.IsSignedOut);
            Assert.False(viewModel.IsSignedIn);
            Assert.False(viewModel.IsLoginPageVisible);
            Assert.True(viewModel.IsCloudStatusVisible);
            Assert.Equal("Not signed in", viewModel.CloudStatusMessage);
            Assert.True(store.Load().ContinueWithoutCloud);
            Assert.True(viewModel.IsModbusSetupVisible);
            viewModel.ContinueWithoutModbusCommand.Execute(null);

            restarted = CreateViewModel(store, http);
            Assert.True(restarted.IsSignedOut);
            Assert.False(restarted.IsLoginPageVisible);
            restarted.OpenSettingsCommand.Execute(null);
            Assert.True(restarted.IsSettingsPageVisible);
            await restarted.BackToMainCommand.ExecuteAsync(null);
            Assert.False(restarted.IsSettingsPageVisible);
            restarted.OpenSettingsCommand.Execute(null);
            restarted.OpenSignInCommand.Execute(null);
            Assert.True(restarted.IsLoginPageVisible);

            restarted.Username = "demo";
            restarted.Password = "demo";
            await restarted.SignInCommand.ExecuteAsync(null);
            Assert.True(restarted.IsSignedIn);
            Assert.False(restarted.IsSignedOut);
            Assert.False(store.Load().ContinueWithoutCloud);

            await restarted.SignOutCommand.ExecuteAsync(null);
            Assert.True(restarted.IsSignedOut);
            Assert.False(restarted.IsLoginPageVisible);
            Assert.True(store.Load().ContinueWithoutCloud);
            Assert.Null(store.Load().AccessToken);
            Assert.Equal(0, handler.RequestCount);
        }
        finally
        {
            viewModel.OnApplicationDeactivated();
            restarted?.OnApplicationDeactivated();
            File.Delete(path);
        }
    }

    [Fact]
    public async Task BatteryGaugeColourSettingPersistsAcrossRestartAndSignOut()
    {
        var path = Path.GetTempFileName();
        using var http = new HttpClient(new StubHandler(_ => throw new InvalidOperationException("Unexpected cloud request.")));
        var store = new AppSettingsStore(path);
        var viewModel = CreateViewModel(store, http);
        MainViewModel? restarted = null;
        try
        {
            Assert.True(viewModel.ChangeBatteryGaugeColourWhenOffGrid);
            viewModel.ChangeBatteryGaugeColourWhenOffGrid = false;
            Assert.False(store.Load().ChangeBatteryGaugeColourWhenOffGrid);

            restarted = CreateViewModel(store, http);
            Assert.False(restarted.ChangeBatteryGaugeColourWhenOffGrid);
            await restarted.SignOutCommand.ExecuteAsync(null);
            Assert.False(store.Load().ChangeBatteryGaugeColourWhenOffGrid);

            restarted.ChangeBatteryGaugeColourWhenOffGrid = true;
            Assert.True(store.Load().ChangeBatteryGaugeColourWhenOffGrid);
        }
        finally
        {
            viewModel.OnApplicationDeactivated();
            restarted?.OnApplicationDeactivated();
            File.Delete(path);
        }
    }

    [Fact]
    public void BatteryGaugeColourDefaultsOnForExistingSettings()
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}");
        Assert.NotNull(settings);
        Assert.True(settings.ChangeBatteryGaugeColourWhenOffGrid);
    }

    [Fact]
    public async Task SignedOutStartupPollsModbusAndResumesAfterActivationWithoutCloudRequests()
    {
        var path = Path.GetTempFileName();
        using var server = new SigenModbusClientTests.ModbusServer { BackupSocRaw = 157 };
        var handler = new StubHandler(_ => throw new InvalidOperationException("Unexpected cloud request."));
        using var http = new HttpClient(handler);
        var store = new AppSettingsStore(path);
        store.Save(new AppSettings { ContinueWithoutCloud = true, UseModbus = true, ModbusHost = "127.0.0.1", ModbusPort = server.Port, ShowEnergyPrices = true });
        var viewModel = CreateViewModel(store, http);
        try
        {
            await WaitForAsync(viewModel, () => viewModel.BatteryReservePercent == 15.7);
            Assert.Equal("0%", viewModel.BatterySoc);
            Assert.True(viewModel.IsSignedOut);
            Assert.Equal("Not signed in", viewModel.CloudStatusMessage);
            Assert.Contains(server.Requests, request => request.Address == 30000);

            viewModel.OnApplicationDeactivated();
            var resumed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            server.RequestReceived += () => resumed.TrySetResult();
            viewModel.OnApplicationActivated();
            await resumed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(viewModel.IsLoginPageVisible);
            viewModel.OpenSettingsCommand.Execute(null);
            await viewModel.BackToMainCommand.ExecuteAsync(null);
            Assert.Equal(0, handler.RequestCount);
        }
        finally
        {
            viewModel.OnApplicationDeactivated();
            File.Delete(path);
        }
    }

    [Fact]
    public async Task CloudReauthenticationFailureStillOpensLogin()
    {
        var path = Path.GetTempFileName();
        using var http = new HttpClient(new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/openapi/system" => Json(HttpStatusCode.OK, "{\"code\":0,\"data\":\"[{\\\"systemId\\\":\\\"1\\\",\\\"systemName\\\":\\\"Home\\\",\\\"onOffGridStatus\\\":\\\"onGrid\\\"}]\"}"),
            "/openapi/auth/login/password" => Json(HttpStatusCode.OK, "{\"code\":1,\"message\":\"authentication failed\",\"data\":null}"),
            _ => Json(HttpStatusCode.Unauthorized, "{}"),
        }));
        var store = new AppSettingsStore(path);
        store.Save(new AppSettings { Username = "user", Password = "password", SavePassword = true, AccessToken = "token", AccessTokenExpiresAt = DateTimeOffset.UtcNow.AddHours(1) });
        var viewModel = CreateViewModel(store, http);
        try
        {
            await WaitForAsync(viewModel, () => viewModel.IsLoginPageVisible && viewModel.StatusMessage.Contains("authentication failed", StringComparison.OrdinalIgnoreCase));
            Assert.False(viewModel.IsSignedOut);
            Assert.False(store.Load().ContinueWithoutCloud);
            Assert.False(viewModel.IsSignedIn);
        }
        finally
        {
            viewModel.OnApplicationDeactivated();
            File.Delete(path);
        }
    }

    private static MainViewModel CreateViewModel(AppSettingsStore store, HttpClient http) =>
        new(store, http, _ => { });

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body) };

    private static async Task WaitForAsync(MainViewModel viewModel, Func<bool> condition, string? propertyName = null)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if ((propertyName is null || args.PropertyName == propertyName) && condition())
            {
                completion.TrySetResult();
            }
        }

        viewModel.PropertyChanged += Changed;
        try
        {
            if (condition())
            {
                return;
            }
            await completion.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            viewModel.PropertyChanged -= Changed;
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        private int requestCount;
        public int RequestCount => Volatile.Read(ref requestCount);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref requestCount);
            return Task.FromResult(respond(request));
        }
    }
}
