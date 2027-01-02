<p align="center"><img src="docs/images/icon.png" width="96" alt=""></p>
<h1 align="center">OnvifLens</h1>
<p align="center">A modern Windows tool for finding, viewing and configuring ONVIF cameras, with a close look at their events, metadata and analytics rules.</p>

![Live video](docs/images/live.png)

OnvifLens is a fork of **ONVIF Device Manager (ODM)**, the open source tool first written by Synesis and later kept alive by Apra Labs. It keeps what made ODM useful, moves it to a current code base and adds tools for people who work with camera analytics. See [Credits](#credits) for where it comes from.

The pictures on this page show made-up cameras and drawn scenes.

## What's new

### See what a camera reports

- **Metadata page**: whether the stream is arriving, what is active right now, and every event in plain words, with its XML one click away.
- **Events page**: the same readable list for the camera's event subscription, with topics and filters.
- **Search** in the event list, by rule, object, topic or value.
- **Export** events as CSV, or as text with the full XML.
- **Save events to disk** as they arrive, in dated files that are easy to process with other tools.
- Metadata that arrives in several packets is joined properly, and incomplete documents are counted instead of shown as broken XML.

![Metadata page](docs/images/metadata.png)

![Searching the event list](docs/images/events.png)

### Work on analytics rules

- Export a camera's rules and analytics modules, with the settings each type allows, to one JSON file that explains itself, so an AI assistant can help you tune them.
- Open and edit rules whose types the camera doesn't fully describe.
- Edit the points of lines and areas as numbers.

![Analytics rules](docs/images/rules.png)

![Editing the line of a rule](docs/images/rule-edit.png)

### Manage many cameras

- **A login per camera**, next to the shared one. Logins are encrypted for your Windows account.
- The list shows each camera's state: online, login refused, answered with an error, or can't be reached, with the reason.
- Pin the cameras you use most to the top.
- Copy a camera's stream or snapshot address. The login is left out.
- IPv4 is preferred where a camera has it, and IPv6 works where it doesn't.
- Busy cameras are asked again after a pause, and then one request at a time.

### Safer changes

- A question comes before anything that is hard to undo: reboot, factory reset, firmware upgrade, restore, a new network address, and deleting users, profiles, presets, rules or certificates.
- The Time page shows how far the camera's clock is from your PC's.
- After an unexpected error the app tells you what happened and stays open.

### A new look

- Reworked main window, settings, events, metadata and PTZ pages, with light and dark colours and high-contrast symbols.
- PTZ: hold to move, move in steps or go to a position, with presets beside the video.

![PTZ control in dark colours](docs/images/ptz.png)

## A lifted code base

| Part | ODM fork it started from | OnvifLens |
|---|---|---|
| Platform | .NET Framework 4.0 to 4.8, mixed | .NET 10, 64-bit, .NET included |
| ONVIF calls | WCF in .NET Framework | System.ServiceModel 10 |
| Discovery | WCF Discovery | Own WS-Discovery code |
| F# | FSharp.Core 3.0 | FSharp.Core 10 |
| UI framework | Prism 4.1, Unity 2.1 | Prism 8.1, Unity 5.11 |
| Reactive code | Rx 2.0 | System.Reactive 6.0 |
| RTSP | live555 from 2013 | live555 2026.12.29 |
| Link to the video player | .NET Remoting and C++/CLI | Named pipe and a native DLL |
| Camera web pages | Internet Explorer engine | Microsoft Edge WebView2 |
| Certificates | BouncyCastle | Windows' own certificate classes |
| Packages | A list per project | NuGet, with all versions in one file |
| Installer | Visual Studio setup project | WiX 5 |

HTTPS cameras, H.265 video and FFmpeg 7.1 came with the Apra Labs fork and are kept.

## Build it

You need Windows, the .NET 10 SDK, and Visual Studio or its Build Tools with the C++ tools (toolset v142). In a developer prompt:

    package.bat

The finished app is in `build`. It runs from that folder, on a PC without .NET too. To make the MSI installer from it:

    dotnet build odm.setup/odm.setup.wixproj -c Release -p:ProductVersion=3.0.0

The app is called OnvifLens. The source projects keep their `odm` names.

## Languages

English, Russian, Traditional Chinese and Spanish (thanks to [wolfbelmi88](https://sourceforge.net/u/wolfbelmi88/profile)). Most of the newer screens are in English only.

## Credits

- **Synesis** wrote [ONVIF Device Manager](https://sourceforge.net/projects/onvifdm/). The credit for the original remains with its authors.
- **[Apra Labs](https://github.com/Apra-Labs/ONVIF-Device-Manager)** kept the project alive and building. OnvifLens is forked from their version.
- OnvifLens is an independent, modified version, changed since December 2026. It isn't made or endorsed by Synesis, Apra Labs or ONVIF.

## License

GNU General Public License version 2.0 (GPLv2), like the original.
