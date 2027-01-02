[![ODM](https://github.com/Apra-Labs/ONVIF-Device-Manager/actions/workflows/odm.yml/badge.svg)](https://github.com/Apra-Labs/ONVIF-Device-Manager/actions/workflows/odm.yml)

# OnvifLens
A modified version of ONVIF Device Manager (ODM), changed since December 2026: .NET 10, a current live555, a login per device, metadata tools, and light and dark colours. The app and its installer are named OnvifLens; the source projects keep their `odm` names.

mirror of http://sourceforge.net/projects/onvifdm/
# License
GNU General Public License version 2.0 (GPLv2)
# Building
Needs the .NET 10 SDK, and Visual Studio or its Build Tools with the C++ tools (toolset v142) for the video player. In a developer prompt:

    package.bat

That builds the app into `build`, complete with .NET itself, so it runs from that folder on a PC without .NET. Packages come from NuGet, with their versions in `Directory.Packages.props`. Visual Studio 2026 opens `odm.sln`.

The tests: `dotnet test odm/odm.tests/odm.tests.csproj -c Release`

# Installer
The MSI installer is built from `build` with `dotnet build odm.setup/odm.setup.wixproj -c Release -p:ProductVersion=3.0.61`. 

# Language Support
 - English
 - Russian
 - Traditional Chinese
 - Spanish thanks [wolfbelmi88](https://sourceforge.net/u/wolfbelmi88/profile)

# Disclaimer
The credit for this open source project remains with the original authors (synesis.ru).
The current fork attempts to keep the project alive and make sure new builds can be easily built/debugged
Apra Labs Inc. is happy to support the incredible OSS community.


