# KietPass

KietPass is a small Windows tray app that watches saved Wi-Fi networks and signs in to the KIET captive portal when needed.

## Download

Download **KietPass.exe** from the [latest release](../../releases/latest). It is a self-contained Windows x64 app; .NET does not need to be installed. Windows may show a SmartScreen warning because the app is not code-signed.

## Set up

1. Run `KietPass.exe`.
2. Add a profile for each Wi-Fi network: enter its exact SSID, your **Username**, and password.
3. Keep **Sign in automatically** and **Launch KietPass when I sign in to Windows** enabled if you want hands-off reconnects.
4. Click **Save profile**. Close the window to keep KietPass running in the system tray.

The KIET portal address is built into the app: `http://172.16.16.16:8090/httpclient.html`. Passwords are protected with Windows DPAPI for the current Windows account.

KietPass checks connectivity every 30 seconds. It only submits credentials when the current SSID matches a saved profile and Windows reports that a captive portal is blocking access. Use **Check Wi-Fi now** in the app or tray menu for an immediate check.

The network dashboard shows signal strength and Wi-Fi link details. **Reconnects this session** counts successful portal sign-ins since KietPass was opened and resets when the app exits. The dashboard adapts its layout to the available window size.

## Portal support

KietPass uses the KIET portal's `login.xml` sign-in request. If the portal asks for an extra verification step, sign in through the browser once. The app will show the portal's response when it rejects credentials or requires attention.

## Build from source

Install the .NET 8 SDK on Windows and run:

```powershell
dotnet run
```

To publish a standalone executable locally:

```powershell
dotnet publish KietPass.csproj --configuration Release --runtime win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true --output publish
```

Push a version tag such as `v0.5.0` to build and attach `KietPass.exe` to a GitHub Release through Actions.
