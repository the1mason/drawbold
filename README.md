# Drawbold

Turns a Samsung Galaxy Tab into a pen display for the Mac: a real extended display with S Pen pressure, tilt and hover, over USB.

Status: phase 3, a working display with a lossy picture. Nothing to install yet.

Tested on macOS 27. The build targets macOS 14 and later; versions before 27 are untested.

- [Requirements](docs/requirements.md)
- [Roadmap](docs/roadmap.md)
- [Architecture](docs/architecture.md)
- [Decisions](docs/decisions.md)

Licence: GPL-3.0-or-later. Third-party notices are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Building

Needs an Apple Silicon Mac with Xcode, the .NET 11 SDK with the `macos` workload, Android Studio with SDK 37 and NDK 30.0.16248370, and Homebrew `libusb` and `android-platform-tools`.

```sh
tools/setup-signing.sh                      # once: creates the development signing certificate
dotnet build Drawbold.slnx                  # Mac host
dotnet test tests/Drawbold.Architecture.Tests
(cd client/android && ./gradlew assembleDebug)   # Android client
```
