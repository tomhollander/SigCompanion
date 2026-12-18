using System.Text.Json;
using SigCompanion.Models;
using SigCompanion.Services;
using SigCompanion.ViewModels;

namespace SigCompanion.Lib.Tests;

public sealed class ModbusSetupTests
{
    [Fact]
    public async Task FirstRunSkipIsRememberedAcrossRestartAndSignOut()
    {
        var path = Path.GetTempFileName();
        using var http = new HttpClient(new NoCloudHandler());
        var store = new AppSettingsStore(path);
        var viewModel = CreateViewModel(store, http);
        MainViewModel? restarted = null;
        try
        {
            Assert.True(viewModel.IsLoginPageVisible);
            Assert.False(store.Load().ModbusSetupCompleted);
            await viewModel.ContinueWithoutCloudCommand.ExecuteAsync(null);
            Assert.True(viewModel.IsModbusSetupVisible);
            Assert.Equal(string.Empty, viewModel.ModbusSetupHost);
            Assert.Equal(502, viewModel.ModbusSetupPort);

            restarted = CreateViewModel(store, http);
            Assert.True(restarted.IsModbusSetupVisible);
            restarted.ContinueWithoutModbusCommand.Execute(null);
            Assert.False(restarted.IsModbusSetupVisible);
            Assert.True(store.Load().ModbusSetupCompleted);
            Assert.False(store.Load().UseModbus);

            restarted.OnApplicationDeactivated();
            restarted = CreateViewModel(store, http);
            Assert.False(restarted.IsModbusSetupVisible);
            Assert.False(restarted.IsLoginPageVisible);
            await restarted.SignOutCommand.ExecuteAsync(null);
            Assert.False(restarted.IsModbusSetupVisible);
            Assert.True(store.Load().ModbusSetupCompleted);
        }
        finally
        {
            viewModel.OnApplicationDeactivated();
            restarted?.OnApplicationDeactivated();
            File.Delete(path);
        }
    }

    [Fact]
    public async Task FirstRunDemoSignInShowsSetup()
    {
        var path = Path.GetTempFileName();
        using var http = new HttpClient(new NoCloudHandler());
        var store = new AppSettingsStore(path);
        var viewModel = CreateViewModel(store, http);
        try
        {
            viewModel.Username = "demo";
            viewModel.Password = "demo";
            await viewModel.SignInCommand.ExecuteAsync(null);
            Assert.True(viewModel.IsSignedIn);
            Assert.True(viewModel.IsModbusSetupVisible);
            viewModel.ContinueWithoutModbusCommand.Execute(null);
            Assert.True(viewModel.IsSignedIn);
            Assert.False(viewModel.IsModbusSetupVisible);
        }
        finally
        {
            viewModel.OnApplicationDeactivated();
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ConnectValidatesThenPersistsOnlyAfterSuccessfulModbusRead()
    {
        var path = Path.GetTempFileName();
        using var server = new SigenModbusClientTests.ModbusServer { FailPlant = true };
        using var http = new HttpClient(new NoCloudHandler());
        var store = new AppSettingsStore(path);
        var viewModel = CreateViewModel(store, http);
        MainViewModel? restarted = null;
        try
        {
            await viewModel.ContinueWithoutCloudCommand.ExecuteAsync(null);
            await viewModel.ConnectModbusCommand.ExecuteAsync(null);
            Assert.Contains("IP address", viewModel.ModbusSetupError);
            Assert.False(store.Load().ModbusSetupCompleted);

            viewModel.ModbusSetupHost = "127.0.0.1";
            viewModel.ModbusSetupPort = 0;
            await viewModel.ConnectModbusCommand.ExecuteAsync(null);
            Assert.Contains("port", viewModel.ModbusSetupError);
            Assert.False(store.Load().ModbusSetupCompleted);

            viewModel.ModbusSetupPort = server.Port;
            await viewModel.ConnectModbusCommand.ExecuteAsync(null);
            Assert.Contains("Unable to connect", viewModel.ModbusSetupError);
            Assert.True(viewModel.IsModbusSetupVisible);
            Assert.False(store.Load().ModbusSetupCompleted);
            Assert.False(store.Load().UseModbus);

            server.FailPlant = false;
            await viewModel.ConnectModbusCommand.ExecuteAsync(null);
            Assert.False(viewModel.IsModbusSetupVisible);
            Assert.True(viewModel.UseModbus);
            Assert.Equal("127.0.0.1", store.Load().ModbusHost);
            Assert.Equal(server.Port, store.Load().ModbusPort);
            Assert.True(store.Load().ModbusSetupCompleted);
            Assert.Contains(server.Requests, request => request.Address == 30000);
            await WaitForBatteryAsync(viewModel);

            viewModel.OnApplicationDeactivated();
            restarted = CreateViewModel(store, http);
            Assert.False(restarted.IsModbusSetupVisible);
            Assert.True(restarted.UseModbus);
            await WaitForBatteryAsync(restarted);
        }
        finally
        {
            viewModel.OnApplicationDeactivated();
            restarted?.OnApplicationDeactivated();
            File.Delete(path);
        }
    }

    [Fact]
    public void ExistingSettingsWithoutSetupFlagDoNotShowFirstRunDialog()
    {
        var oldSettings = JsonSerializer.Deserialize<AppSettings>("{\"ContinueWithoutCloud\":true}")!;
        Assert.True(oldSettings.ModbusSetupCompleted);
        var path = Path.GetTempFileName();
        using var http = new HttpClient(new NoCloudHandler());
        var store = new AppSettingsStore(path);
        store.Save(oldSettings);
        var viewModel = CreateViewModel(store, http);
        try
        {
            Assert.True(viewModel.IsSignedOut);
            Assert.False(viewModel.IsLoginPageVisible);
            Assert.False(viewModel.IsModbusSetupVisible);
        }
        finally
        {
            viewModel.OnApplicationDeactivated();
            File.Delete(path);
        }
    }

    private static MainViewModel CreateViewModel(AppSettingsStore store, HttpClient http) =>
        new(store, http, _ => { });

    private static async Task WaitForBatteryAsync(MainViewModel viewModel)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(viewModel.BatterySoc) && viewModel.BatterySoc == "0%")
            {
                completion.TrySetResult();
            }
        }

        viewModel.PropertyChanged += Changed;
        try
        {
            if (viewModel.BatterySoc != "0%")
            {
                await completion.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }
        finally
        {
            viewModel.PropertyChanged -= Changed;
        }
    }

    private sealed class NoCloudHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Unexpected cloud request.");
    }
}
