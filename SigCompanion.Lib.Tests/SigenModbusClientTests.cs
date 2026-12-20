using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using SigCompanion.Lib.Sigen.Modbus;

namespace SigCompanion.Lib.Tests;

public sealed class SigenModbusClientTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ReadsChargersIndependentlyAndDoesNotRetryFailures(bool failDc, bool failAc)
    {
        using var server = new ModbusServer { FailDc = failDc, FailAc = failAc };
        using var client = new SigenModbusClient("127.0.0.1", server.Port, 247);

        var first = await client.GetPlantInformationAsync();
        server.FailDc = false;
        server.FailAc = false;
        var second = await client.GetPlantInformationAsync();

        Assert.Equal(failDc ? null : -1.234m, first.DcEvChargingPower);
        Assert.Equal(failAc ? null : 7.654m, first.AcEvChargingPower);
        Assert.Equal(first.DcEvChargingPower, second.DcEvChargingPower);
        Assert.Equal(first.AcEvChargingPower, second.AcEvChargingPower);
        Assert.Equal(failDc ? 1 : 2, server.Requests.Count(request => request.Address == 31502));
        Assert.Equal(failAc ? 1 : 2, server.Requests.Count(request => request.Address == 32003));
        Assert.All(server.Requests.Where(request => request.Address is 31502 or 32003), request =>
        {
            Assert.Equal(3, request.Function);
            Assert.Equal(2, request.Count);
        });
        Assert.All(server.Requests.Where(request => request.Address is 30000 or 30284 or 30194), request =>
            Assert.Equal(3, request.Function));

        using var newSession = new SigenModbusClient("127.0.0.1", server.Port, 247);
        var refreshed = await newSession.GetPlantInformationAsync();
        Assert.Equal(-1.234m, refreshed.DcEvChargingPower);
        Assert.Equal(7.654m, refreshed.AcEvChargingPower);
    }

    [Theory]
    [InlineData(false, 0, 0d)]
    [InlineData(false, 9876, 9.876)]
    [InlineData(false, -1234, -1.234)]
    [InlineData(true, 0, 4.656)]
    public async Task UsesMeasuredTotalLoadOrApproximatesWhenUnsupported(bool failTotalLoad, int rawLoad, double expectedLoad)
    {
        using var server = new ModbusServer
        {
            FailTotalLoad = failTotalLoad,
            TotalLoadRaw = rawLoad,
            PlantActivePowerRaw = 4321,
            GridSensorActivePowerRaw = -1234,
            ThirdPartyInverterActivePowerRaw = 1569
        };
        using var client = new SigenModbusClient("127.0.0.1", server.Port, 247);

        var plant = await client.GetPlantInformationAsync();

        Assert.Equal((decimal)expectedLoad, plant.TotalLoadPower);
        Assert.Equal(4.321m, plant.PlantActivePower);
        Assert.Equal(-1.234m, plant.GridSensorActivePower);
        Assert.Equal(1.569m, plant.ThirdPartyInverterActivePower);
        Assert.Equal(-1.234m, plant.DcEvChargingPower);
        Assert.Equal(7.654m, plant.AcEvChargingPower);
        Assert.Equal(((byte)3, (ushort)30284, (ushort)2), Assert.Single(server.Requests.Where(request => request.Address == 30284)));

        server.FailTotalLoad = false;
        server.TotalLoadRaw = 12345;
        Assert.Equal(12.345m, (await client.GetPlantInformationAsync()).TotalLoadPower);
        Assert.Equal(2, server.Requests.Count(request => request.Address == 30284));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApproximatesTotalLoadAfterTransportRetryFails(bool resetConnection)
    {
        using var server = new ModbusServer
        {
            FaultAddress = 30284,
            PlantActivePowerRaw = -4321,
            GridSensorActivePowerRaw = 1234,
            ThirdPartyInverterActivePowerRaw = -1569
        };
        var fault = resetConnection ? ResponseFault.ResetConnection : ResponseFault.TruncatedPayload;
        server.ResponseFaults.Enqueue(fault);
        server.ResponseFaults.Enqueue(fault);
        using var client = new SigenModbusClient("127.0.0.1", server.Port, 247);

        var plant = await client.GetPlantInformationAsync();

        Assert.Equal(-4.656m, plant.TotalLoadPower);
        Assert.Equal(2, server.Requests.Count(request => request.Address == 30284));
        Assert.Equal(3, server.ConnectionCount);
        Assert.Equal(-1.234m, plant.DcEvChargingPower);
        Assert.Equal(7.654m, plant.AcEvChargingPower);
    }

    [Fact]
    public async Task DoesNotApproximateTotalLoadWhenCanceledDuringRead()
    {
        using var cancellation = new CancellationTokenSource();
        using var server = new ModbusServer { FaultAddress = 30284 };
        server.ResponseFaults.Enqueue(ResponseFault.TruncatedPayload);
        server.RequestReceived += () =>
        {
            if (server.Requests.Last().Address == 30284)
            {
                cancellation.Cancel();
            }
        };
        using var client = new SigenModbusClient("127.0.0.1", server.Port, 247);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetPlantInformationAsync(cancellation.Token));
        Assert.Single(server.Requests.Where(request => request.Address == 30284));
        Assert.DoesNotContain(server.Requests, request => request.Address == 30194);
    }

    [Fact]
    public async Task StillSurfacesRequiredPlantReadFailure()
    {
        using var server = new ModbusServer { FailPlant = true };
        using var client = new SigenModbusClient("127.0.0.1", server.Port, 247);

        await Assert.ThrowsAnyAsync<IOException>(() => client.GetPlantInformationAsync());
        Assert.Equal(((byte)3, (ushort)30000, (ushort)72), Assert.Single(server.Requests));
    }

    [Theory]
    [InlineData(0, 0d)]
    [InlineData(157, 15.7)]
    [InlineData(1000, 100d)]
    [InlineData(65535, null)]
    public async Task ReadsBackupSocFromOneHoldingRegister(int rawValue, double? expectedPercent)
    {
        using var server = new ModbusServer { BackupSocRaw = (ushort)rawValue };
        using var client = new SigenModbusClient("127.0.0.1", server.Port, 247);

        var percent = await client.GetBackupSocAsync();

        Assert.Equal((decimal?)expectedPercent, percent);
        Assert.Equal(((byte)3, (ushort)40046, (ushort)1), Assert.Single(server.Requests));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReconnectsAndRetriesAfterIncompleteResponse(bool truncatePayload)
    {
        using var server = new ModbusServer { BackupSocRaw = 157 };
        server.ResponseFaults.Enqueue(truncatePayload ? ResponseFault.TruncatedPayload : ResponseFault.TruncatedHeader);
        using var client = new SigenModbusClient("127.0.0.1", server.Port, 247);

        Assert.Equal(15.7m, await client.GetBackupSocAsync());
        Assert.Equal(2, server.ConnectionCount);
        Assert.Equal(new[] { ((byte)3, (ushort)40046, (ushort)1), ((byte)3, (ushort)40046, (ushort)1) }, server.Requests.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReconnectsOnceAfterConnectionReset(bool resetRetry)
    {
        using var server = new ModbusServer { BackupSocRaw = 157 };
        server.ResponseFaults.Enqueue(ResponseFault.ResetConnection);
        if (resetRetry)
        {
            server.ResponseFaults.Enqueue(ResponseFault.ResetConnection);
        }
        using var client = new SigenModbusClient("127.0.0.1", server.Port, 247);

        if (resetRetry)
        {
            var error = await Assert.ThrowsAsync<IOException>(() => client.GetBackupSocAsync());
            Assert.IsType<SocketException>(error.InnerException);
        }
        else
        {
            Assert.Equal(15.7m, await client.GetBackupSocAsync());
        }

        Assert.Equal(2, server.ConnectionCount);
        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public async Task SurfacesEndOfStreamAfterOneRetry()
    {
        using var server = new ModbusServer();
        server.ResponseFaults.Enqueue(ResponseFault.TruncatedHeader);
        server.ResponseFaults.Enqueue(ResponseFault.TruncatedPayload);
        using var client = new SigenModbusClient("127.0.0.1", server.Port, 247);

        await Assert.ThrowsAsync<EndOfStreamException>(() => client.GetBackupSocAsync());
        Assert.Equal(2, server.ConnectionCount);
        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public async Task DoesNotRetryWhenCanceledDuringRead()
    {
        using var cancellation = new CancellationTokenSource();
        using var server = new ModbusServer();
        server.ResponseFaults.Enqueue(ResponseFault.TruncatedHeader);
        server.RequestReceived += cancellation.Cancel;
        using var client = new SigenModbusClient("127.0.0.1", server.Port, 247);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetBackupSocAsync(cancellation.Token));
        Assert.Equal(1, server.ConnectionCount);
        Assert.Single(server.Requests);
    }

    internal enum ResponseFault
    {
        TruncatedHeader,
        TruncatedPayload,
        ResetConnection
    }

    internal sealed class ModbusServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _cancellation = new();
        private readonly Task _acceptTask;
        private int _connectionCount;

        public ModbusServer()
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _acceptTask = AcceptConnectionsAsync();
        }

        public int Port { get; }
        public bool FailDc { get; set; }
        public bool FailAc { get; set; }
        public bool FailPlant { get; set; }
        public bool FailTotalLoad { get; set; }
        public int TotalLoadRaw { get; set; }
        public int PlantActivePowerRaw { get; init; }
        public int GridSensorActivePowerRaw { get; init; }
        public int ThirdPartyInverterActivePowerRaw { get; init; }
        public ushort? FaultAddress { get; init; }
        public ushort BackupSocRaw { get; init; }
        public int ConnectionCount => Volatile.Read(ref _connectionCount);
        public ConcurrentQueue<ResponseFault> ResponseFaults { get; } = new();
        public ConcurrentQueue<(byte Function, ushort Address, ushort Count)> Requests { get; } = new();
        public event Action? RequestReceived;

        private async Task AcceptConnectionsAsync()
        {
            try
            {
                while (!_cancellation.IsCancellationRequested)
                {
                    var client = await _listener.AcceptTcpClientAsync(_cancellation.Token);
                    Interlocked.Increment(ref _connectionCount);
                    _ = HandleConnectionAsync(client);
                }
            }
            catch (OperationCanceledException) when (_cancellation.IsCancellationRequested)
            {
            }
        }

        private async Task HandleConnectionAsync(TcpClient client)
        {
            using (client)
            {
                try
                {
                    var stream = client.GetStream();
                    var request = new byte[12];
                    while (!_cancellation.IsCancellationRequested)
                    {
                        await stream.ReadExactlyAsync(request, _cancellation.Token);
                        var function = request[7];
                        var address = BinaryPrimitives.ReadUInt16BigEndian(request.AsSpan(8));
                        var count = BinaryPrimitives.ReadUInt16BigEndian(request.AsSpan(10));
                        Requests.Enqueue((function, address, count));
                        RequestReceived?.Invoke();
                        var fail = (address == 30000 && FailPlant) || (address == 30284 && FailTotalLoad) || (address == 31502 && FailDc) || (address == 32003 && FailAc);
                        var response = new byte[fail ? 9 : 9 + count * 2];
                        request.AsSpan(0, 4).CopyTo(response);
                        BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(4), (ushort)(response.Length - 6));
                        response[6] = request[6];
                        response[7] = fail ? (byte)(function | 0x80) : function;
                        response[8] = fail ? (byte)2 : (byte)(count * 2);
                        if (!fail && address is 31502 or 32003)
                        {
                            BinaryPrimitives.WriteInt32BigEndian(response.AsSpan(9), address == 31502 ? -1234 : 7654);
                        }
                        else if (!fail && address == 30000)
                        {
                            BinaryPrimitives.WriteInt32BigEndian(response.AsSpan(9 + (30031 - 30000) * 2), PlantActivePowerRaw);
                            BinaryPrimitives.WriteInt32BigEndian(response.AsSpan(9 + (30005 - 30000) * 2), GridSensorActivePowerRaw);
                        }
                        else if (!fail && address is 30284 or 30194)
                        {
                            BinaryPrimitives.WriteInt32BigEndian(response.AsSpan(9), address == 30284 ? TotalLoadRaw : ThirdPartyInverterActivePowerRaw);
                        }
                        else if (address == 40046)
                        {
                            BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(9), BackupSocRaw);
                        }

                        if ((FaultAddress is null || FaultAddress == address) && ResponseFaults.TryDequeue(out var fault))
                        {
                            if (fault == ResponseFault.ResetConnection)
                            {
                                client.Client.Close(0);
                            }
                            else
                            {
                                var truncatedLength = fault == ResponseFault.TruncatedHeader ? 3 : response.Length - 1;
                                await stream.WriteAsync(response.AsMemory(0, truncatedLength), _cancellation.Token);
                            }

                            return;
                        }

                        await stream.WriteAsync(response, _cancellation.Token);
                    }
                }
                catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
                {
                }
            }
        }

        public void Dispose()
        {
            _cancellation.Cancel();
            _listener.Stop();
            _acceptTask.GetAwaiter().GetResult();
            _cancellation.Dispose();
        }
    }
}
