## Linux Packaging (Flatpak)

Build on Linux or in a WSL2 Linux distribution with the **Linux .NET 10 SDK** and Flatpak tooling installed. On Ubuntu or Debian:

```sh
sudo apt install flatpak flatpak-builder
flatpak remote-add --user --if-not-exists flathub https://dl.flathub.org/repo/flathub.flatpakrepo
flatpak install --user flathub org.freedesktop.Platform//25.08 org.freedesktop.Sdk//25.08
```

From the repository root in Linux or WSL2, build and install the bundle:

```sh
bash packaging/flatpak/build.sh
flatpak install --user "./artifacts/flatpak/SigCompanion-$(flatpak --default-arch).flatpak"
flatpak run com.thirtyhippos.sigcompanion
```

The build produces a self-contained `.flatpak` file for the build machine's architecture (`x86_64` or `aarch64`). Upload that file to a release to distribute it directly; this is not a Flathub submission and does not provide automatic updates. Recipients need Flatpak and `org.freedesktop.Platform//25.08` from Flathub, but not the .NET SDK, Flatpak Builder, or the Freedesktop SDK.

Running the app requires an X11 or XWayland session (WSLg for WSL2) and D-Bus. On WSL2, enable systemd if the distro has no system D-Bus socket at `/run/dbus/system_bus_socket`. If only the session bus is missing, launch with `dbus-run-session -- flatpak run com.thirtyhippos.sigcompanion`. To smoke-test the dashboard without Sigenergy credentials, sign in as `demo` with a nonempty placeholder password. Testing local Modbus requires network access to the inverter from the Linux environment.

## Flathub submission

Copy these two files to the root of the Flathub submission repository:

- [`com.thirtyhippos.sigcompanion.flathub.yml`](com.thirtyhippos.sigcompanion.flathub.yml), renamed to `com.thirtyhippos.sigcompanion.yml` in the submission.
- [`nuget-sources.json`](nuget-sources.json), with its name unchanged.

The Flathub manifest builds the pinned SigCompanion commit using the Freedesktop 26.08 .NET 10 SDK extension and offline package sources. The launcher, AppStream metadata, icon, and license come from that commit; do not copy them separately. Do not include the local manifest, `build.sh`, or any `.flatpak` bundles in the submission.

The pinned Avalonia desktop build uses X11 on Linux and runs through XWayland in Wayland sessions. Keep `--socket=x11` until the app uses a native Wayland backend: `--socket=wayland` with `--socket=fallback-x11` would hide the X11 socket in a Wayland session, preventing this build from opening its window.

For updates, push the upstream changes before changing the pinned commit. Refresh the NuGet source list when package dependencies change and verify the offline build against the current SDK extension.

