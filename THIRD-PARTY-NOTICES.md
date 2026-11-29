# Third-party notices

ClipDrop's application code is an original MIT implementation. Public projects
and documentation used as references are listed in [docs/FOUNDATION.md](docs/FOUNDATION.md).
No source implementation or asset from those shelf applications is copied or bundled.

Self-contained packages include Microsoft .NET / Windows Desktop runtime
components. Packaging includes `DOTNET-LICENSE.txt` and
`DOTNET-THIRD-PARTY-NOTICES.txt`. See <https://github.com/dotnet/runtime>.

The installer is generated using Inno Setup, a separate build tool. The installer
engine's license: <https://github.com/jrsoftware/issrc/blob/main/license.txt>.
Windows system fonts/icons come from the OS, not redistributed asset files.

Raster decoding includes SkiaSharp 4.154.0 (MIT), Microsoft/Xamarin, and its
Win32 native Skia dependencies. Distributions include the exact package license
as `SKIASHARP-LICENSE.txt` and native dependencies' notices as
`SKIA-THIRD-PARTY-NOTICES.txt`. Source/version:
<https://www.nuget.org/packages/SkiaSharp/4.154.0> and <https://github.com/mono/SkiaSharp>.

## NSIS installer

The Windows test installer uses NSIS3 (https://nsis.sourceforge.io/). Original
compiler/stub notices are included as NSIS-LICENSE.txt in the installed bundle.
The installer stub is distributed under NSIS's original licensing terms; ClipDrop's
application code retains its existing MIT license and NasaatR provenance.


## WPF UI4.3.0

WPF UI and WPF-UI.Abstractions by Leszek Pomianowski and WPF UI Contributors,
MIT licensed. The actual numeric primitive is used through a compact themed
adapter that preserves invalid drafts and scoped defaults. Pinned upstream
commit153baadeaf475875a81a4605881ca5c2dbe53972; NuGet WPF-UI4.3.0.
Full notice: docs/licenses/WPF-UI-MIT.txt.
https://github.com/lepoco/wpfui/tree/153baadeaf475875a81a4605881ca5c2dbe53972

## Lucide rotate-ccw 0.468.0

The Reset icon is Lucide rotate-ccw, pinned to tag0.468.0. ISC licensed,
Copyright(c)2022 Lucide Contributors. Includes the upstream Feather attribution.
Full unmodified notice: docs/licenses/LUCIDE-LICENSE.txt.
https://github.com/lucide-icons/lucide/tree/0.468.0/icons/rotate-ccw.svg
