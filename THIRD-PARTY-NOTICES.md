# Third-party notices

MacBoot is licensed under the [GNU General Public License, version 3 or later](LICENSE). It uses the work of others, listed here with their licences. `tests/MacBoot.Rules.Tests` checks that no package is missing.

## Shipped with MacBoot

| Component | Version | Licence | Used for |
| --- | --- | --- | --- |
| [.NET runtime](https://github.com/dotnet/runtime) | 10.0 | MIT | Running MacBoot. Included in the download, so that nothing has to be installed. |

## Used while building, never shipped

| Package | Version | Licence | Used for |
| --- | --- | --- | --- |
| Microsoft.Windows.CsWin32 | 0.3.382 | MIT | Writes the declarations of the Windows functions that `MacBoot.Storage` calls |

CsWin32 reads Microsoft's descriptions of the Windows interfaces. They come in the packages Microsoft.Windows.SDK.Win32Metadata, Microsoft.Windows.SDK.Win32Docs and Microsoft.Windows.WDK.Win32Metadata, under Microsoft's own terms for the Windows SDK. None of them are part of MacBoot.

## Used by the tests, never shipped

| Package | Version | Licence | Used for |
| --- | --- | --- | --- |
| LTRData.DiscUtils.Fat | 1.0.93 | MIT | Reading MacBoot's FAT32 volumes with somebody else's code |
| LTRData.DiscUtils.HfsPlus | 1.0.93 | MIT | Reading MacBoot's HFS+ volumes with somebody else's code |
| Microsoft.NET.Test.Sdk | 18.13.0 | MIT | Running tests |
| xunit.v3 | 3.2.2 | Apache-2.0 | Writing tests |
| xunit.runner.visualstudio | 4.0.2 | Apache-2.0 | Running tests |

## Apple

MacBoot contains none of Apple's files or code. The macOS installers it reads belong to Apple and stay under Apple's licence. Apple, Mac and macOS are trademarks of Apple Inc. MacBoot has no connection with Apple.
