# Third-party notices

MacBoot is licensed under the [GNU General Public License, version 3 or later](LICENSE). It uses the work of others, listed here with their licences. Tests check that no package is missing.

## Shipped with MacBoot

| Component | Version | Licence | Used for |
| --- | --- | --- | --- |
| Avalonia | 12.2.2 | MIT | The window |
| Avalonia.HarfBuzz | 12.2.2 | MIT | Its text |
| Avalonia.Remote.Protocol | 12.2.2 | MIT | Part of Avalonia. MacBoot doesn't use it |
| Avalonia.Skia | 12.2.2 | MIT | Drawing it |
| Avalonia.Win32 | 12.2.2 | MIT | Its connection to Windows |
| HarfBuzzSharp | 8.3.1.3 | MIT | Calls HarfBuzz |
| HarfBuzzSharp.NativeAssets.Win32 | 8.3.1.3 | MIT | HarfBuzz itself, which arranges letters (libHarfBuzzSharp.dll) |
| [Lucide](https://github.com/lucide-icons/lucide) | 1.97.0 | ISC, parts of it MIT | The icons in the window |
| MicroCom.Runtime | 0.11.7 | MIT | Calls the parts of Windows that Avalonia needs |
| [.NET runtime](https://github.com/dotnet/runtime) | 10.0 | MIT and .NET Library License | Running MacBoot. It's inside the program, so that nothing has to be installed |
| SkiaSharp | 3.119.4 | MIT | Calls Skia |
| SkiaSharp.NativeAssets.Win32 | 3.119.4 | MIT | Skia itself, which draws (libSkiaSharp.dll) |

The app icon was drawn for MacBoot and has MacBoot's licence.

Skia, HarfBuzz and .NET contain the work of many others, under licences of their own. The complete lists are in the folder `licenses` next to the program. Two of them aren't ordinary open-source licences, and MacBoot's own licence has an [additional permission](ADDITIONAL-PERMISSION.md) for them. Whoever uses the finished program or passes it on has to follow these terms for the parts they belong to:

- **.NET runtime.** The source code is under the MIT licence. For the program files on Windows, Microsoft uses its [.NET Library License](https://dotnet.microsoft.com/dotnet_library_license.htm) for the core of the runtime, because that [adds notes to Windows' crash reports](https://github.com/dotnet/core/blob/main/license-information-windows.md). MacBoot turns those reports off for itself.
- **Adobe's DNG SDK.** Skia uses it to read photos from cameras, which MacBoot never does. It can be used and passed on for any purpose, under [Adobe's own terms](https://android.googlesource.com/platform/external/dng_sdk/+/refs/heads/main/LICENSE).

### The MIT License

For Avalonia, MicroCom, SkiaSharp and HarfBuzzSharp:

> Copyright (c) AvaloniaUI OÜ. All Rights Reserved \
> Copyright (c) 2021 Nikita Tsukanov (MicroCom) \
> Copyright (c) 2015-2016 Xamarin, Inc. (SkiaSharp and HarfBuzzSharp) \
> Copyright (c) 2017-2018 Microsoft Corporation (SkiaSharp and HarfBuzzSharp)
>
> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## Used while building, never shipped

| Package | Version | Licence | Used for |
| --- | --- | --- | --- |
| Avalonia.Angle.Windows.Natives | 2.1.27548.20260419 | BSD-3-Clause | Comes with Avalonia.Win32. Named only to leave its library out |
| Microsoft.Windows.CsWin32 | 0.3.382 | MIT | Writes the declarations of the Windows functions that `MacBoot.Storage` calls |

CsWin32 reads Microsoft's descriptions of the Windows interfaces. They come in the packages Microsoft.Windows.SDK.Win32Metadata, Microsoft.Windows.SDK.Win32Docs and Microsoft.Windows.WDK.Win32Metadata, under Microsoft's own terms for the Windows SDK. None of them are part of MacBoot.

## Used by the tests, never shipped

| Package | Version | Licence | Used for |
| --- | --- | --- | --- |
| Avalonia.Headless.XUnit | 12.2.2 | MIT | Opening the window without a screen |
| LTRData.DiscUtils.Fat | 1.0.93 | MIT | Reading MacBoot's FAT32 volumes with somebody else's code |
| LTRData.DiscUtils.HfsPlus | 1.0.93 | MIT | Reading MacBoot's HFS+ volumes with somebody else's code |
| Microsoft.NET.Test.Sdk | 18.13.0 | MIT | Running tests |
| xunit.v3 | 3.2.2 | Apache-2.0 | Writing tests |
| xunit.runner.visualstudio | 4.0.2 | Apache-2.0 | Running tests |

## Apple

MacBoot contains none of Apple's files or code. The macOS installers it reads belong to Apple and stay under Apple's licence. Apple, Mac and macOS are trademarks of Apple Inc. MacBoot has no connection with Apple.
