# Contributing

Thank you for helping. The most useful thing right now is testing on real Windows PCs and real Intel Macs: [Testing](docs/TESTING.md) explains how.

## Before you start

- Read the [rules](CLAUDE.md). MacBoot erases disks, so they are strict, and they apply to everyone.
- For anything bigger than a small fix, open an issue first and describe what you want to change.

## Making a change

1. Build and test: `dotnet build`, then `dotnet test`. There must be no warnings.
2. A fix for a mistake starts with a test that fails.
3. If the behaviour changes, change the documents in the same commit.
4. Keep commits small and say why, not only what.
5. If you add a package, check its licence and list it in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Never put Apple's files into the repository or an issue, not even parts of them. The tests make small packages of their own.

## Reporting a result

Say which Windows version, which USB drive, which macOS version and which Mac you used, and what happened. Results that failed are just as valuable. Attach the log. It holds no serial numbers and no folder names.

## Reporting a problem with safety

If MacBoot offers a drive that it shouldn't, or could erase the wrong one, please say so in the title. That comes before everything else.

## Licence

By contributing you agree that your work is published under the GNU General Public License, version 3 or later.
