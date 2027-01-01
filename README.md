[![ODM](https://github.com/Apra-Labs/ONVIF-Device-Manager/actions/workflows/odm.yml/badge.svg)](https://github.com/Apra-Labs/ONVIF-Device-Manager/actions/workflows/odm.yml)

# OnvifLens
A modified version of ONVIF Device Manager (ODM), changed since December 2026: .NET Framework 4.8, a current live555, a login per device, metadata tools, and light and dark colours. The app and its installer are named OnvifLens; the source projects keep their `odm` names.

mirror of http://sourceforge.net/projects/onvifdm/
# License
GNU General Public License version 2.0 (GPLv2)
# IDE
This fork has been built using Visual Studio Community 2019. Following changes has been done:
1. in VS installer select following individual components:
   - F# desktop language support
   - >NET Framework 2.5 development tools
2. Uses FSharp.Core 8.0, System.Reactive 6, Prism 8.1, Unity 5.11, Extended WPF Toolkit 3.8 and WebView2 from NuGet. The copies in `packages` are part of the repository, so nothing has to be restored.
3. Various other project settings have been fixed to make sure both x64/release and x64/Debug verisons work out of box and have been tested on Windows 11.
4. Added support for TLS1.2 by moving the exe to dotNet4.5, tested with secure camera

# Installer
MSI installer is built with every successful build. [Latest](https://github.com/Apra-Labs/ONVIF-Device-Manager/releases/download/v2.2.250.2-x64-TLS1.2/odm-installer.zip)

# Language Support
 - English
 - Russian
 - Traditional Chinese
 - Spanish thanks [wolfbelmi88](https://sourceforge.net/u/wolfbelmi88/profile)

# Disclaimer
The credit for this open source project remains with the original authors (synesis.ru).
The current fork attempts to keep the project alive and make sure new builds can be easily built/debugged
Apra Labs Inc. is happy to support the incredible OSS community.


