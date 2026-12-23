# Sig Companion

A .NET Avalonia application that allows you to monitor your Sigenergy battery and connected solar
using data from the cloud API and local Modbus interface.

![Sig Companion image](./WindowsPackaging/StoreImages/Poster916.png)

Store installation links:
 - [Android (Google Play)](https://play.google.com/store/apps/details?id=com.thirtyhippos.sigcompanion)
 - [iOS (Apple App Store)](https://apps.apple.com/us/app/sig-companion/id6846248345)
 - [Windows (Microsoft Store)](https://apps.microsoft.com/detail/9P4P4R8PHNBM)
 - [Linux (Flatpak via manual download)](https://github.com/tomhollander/SigCompanion/releases/)

Other information:
 - [FAQs](https://github.com/tomhollander/SigCompanion/wiki/FAQs)
 - [Privacy Policy](https://github.com/tomhollander/SigCompanion/wiki/Privacy-Policy)

On first run, after signing in or choosing **Continue without cloud data**, you can connect
to the local Modbus interface or continue without it. You can change Modbus settings later
in Settings. Historical data, charts, and energy prices require a cloud sign-in; use **Sign In**
in Settings to reconnect to the cloud.

If the Modbus connection drops during a register read, Sig Companion reconnects and retries
that read once before treating it as failed. Modbus protocol errors are not retried.
If total-load register 30284 cannot be read (for example, on older firmware), total load is
approximated as plant active power + grid sensor active power + third-party inverter active power.
The app tries the total-load register again on each refresh.

The battery gauge turns amber when the grid is disconnected. To keep it green instead, turn off
**Change battery gauge colour when off grid** in Settings; the disconnected-grid icon still appears.

## Development setup

Install the .NET SDK specified in `global.json`. For iOS development, use Xcode 27.2 on the Mac
and install the matching .NET iOS workload on both the Windows development machine and the Mac.
The pinned workload set is 10.0.404; Visual Studio installations manage workloads through the
Visual Studio Installer. For CLI-managed installations, run `dotnet workload restore` from the
repository root. Keep the SDK and workload versions aligned between the two machines.

## Running tests

With the .NET 10 SDK, run the tests from the repository root:

```sh
dotnet test SigCompanion.Lib.Tests/SigCompanion.Lib.Tests.csproj
```

The tests use mocked cloud responses and do not require API credentials or mobile workloads.
