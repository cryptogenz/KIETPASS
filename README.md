# KietPass

KietPass is a small Windows tray app that watches one Wi-Fi network and submits your saved credentials when it detects a captive portal.

## Download

Download **KietPass.exe** from the [latest GitHub release](../../releases/latest). It is a self-contained Windows x64 app, so you do not need to install .NET.

Windows may show a SmartScreen warning because this app is not code-signed. Only download the executable from this project's GitHub Releases page.

## Set up

1. Run `KietPass.exe`.
2. Enter your exact Wi-Fi SSID, hostel ID, and password.
3. Leave the provided portal URL or replace it with your hostel's login page.
4. Select **Start with Windows** if you want KietPass to launch automatically.
5. Save the profile. Closing the window keeps the app in the system tray; use its tray menu to exit.

The password is encrypted with Windows DPAPI for the current Windows user. KietPass checks every 30 seconds and only attempts to log in on the configured SSID.

## Portal support

KietPass checks Windows' connectivity-test redirect and falls back to the configured URL. It can submit standard HTML forms with common username and password field names. Some portals require custom fields, JavaScript, or a different sign-in flow and may need an adapter before they work.

## Build from source

Install the .NET 8 SDK on Windows, then run:

```powershell
dotnet run
```

To publish a standalone executable locally:

```powershell
dotnet publish KietPass.csproj --configuration Release --runtime win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true --output publish
```

## Release a new version

Push a version tag such as `v1.0.0`. GitHub Actions builds `KietPass.exe` on Windows and attaches it to a GitHub Release. The source repository must have Actions enabled and allow the workflow's default token to create releases.
