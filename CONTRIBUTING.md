# Contributing

Thank you for helping. Everybody is welcome, and most of what's needed isn't code.

## Ways to help

- **Try it on real hardware.** That's what MacBoot needs most: a drive that was started on a real Mac, with an Intel processor or with Apple silicon, and results from Windows 10, from ordinary PCs and with real USB sticks. [Testing](docs/TESTING.md#testing-on-a-real-usb-drive) says how, and [this form](https://github.com/Hashim1999164/MacBoot/issues/new?template=hardware-test.yml) takes the result. Results that failed are just as valuable.
- **Report a mistake** with [this form](https://github.com/Hashim1999164/MacBoot/issues/new?template=bug.yml). A text that's hard to understand is a mistake too.
- **Answer questions** in the [discussions](https://github.com/Hashim1999164/MacBoot/discussions).
- **Write code.** The next large piece is the download from Apple. The [specification](docs/SPEC.md) says what MacBoot is meant to become.

## The rules

MacBoot erases disks, so its [rules](CLAUDE.md) are strict. They bind everybody, human or AI. Please read them before you change anything. These come up most:

1. **People's data comes first.** When a fact about a drive can't be read, the drive is unsafe. Nothing is ever erased without a question that names the drive.
2. **Nothing is faked.** No pretended progress, no placeholder that looks finished, no "success" before it was checked. Say what you tested, and what you didn't.
3. **Never Apple's files.** Not in the repository, not in an issue, not in part. The tests make small packages of their own.
4. **No tracking, no accounts, no ads, no hidden requests.** MacBoot talks to nobody but Apple, and only when the user asks for it.
5. **The window stays small and its words stay plain.** No new setting unless MacBoot can't decide by itself.
6. **Every package has to be worth it.** Check its licence and list it in the [notices](THIRD-PARTY-NOTICES.md).

Many of the rules are tests. Never weaken a test to get a change through. If you think a rule is wrong, open an issue about the rule.

## Making a change

1. For anything larger than a small fix, open an issue first and say what you want to change. That saves you work if it doesn't fit.
2. Fork the repository, and put one topic into one branch.
3. Build and test it. There must be no warnings.

   ```bash
   dotnet build
   ```

   ```bash
   dotnet test
   ```

4. A fix for a mistake starts with a test that fails.
5. If the behaviour changes, change the documents in the same commit.
6. Keep commits small, and say why, not only what.
7. Open a pull request and fill in the form.

Automated tests never write to a real disk. Use image files, or a [virtual PC](docs/TESTING.md#in-a-virtual-windows-pc).

You may use an AI assistant. It has to follow the same rules, and you answer for the result: run it, understand it, and be able to explain it.

## What happens then

- GitHub builds your change and runs all tests on Windows and Linux. They have to pass.
- The maintainer reads it, and may ask questions or for changes. Everything that decides what gets erased is read especially carefully.
- Nothing gets into MacBoot without the maintainer's approval. The licence, what's written to a drive, dropping a version of macOS, and anything new that runs with administrator rights are the maintainer's decisions.
- This is a spare-time project. If nobody answers for two weeks, a friendly reminder is welcome.

Some things won't be accepted, however well they're made: external hard drives as targets, accounts, statistics, advertising, and changes to Apple's files.

## Reporting a problem with safety

If MacBoot offers a drive that it shouldn't, could erase the wrong one, or does something that a package tells it to, please don't open an issue. [Report it privately](SECURITY.md). That comes before everything else.

## Licence

MacBoot is under the [GNU General Public License, version 3 or later](LICENSE), with one [additional permission](ADDITIONAL-PERMISSION.md). By offering a change, you agree that it's published under the same terms, including that permission. Only offer what you wrote yourself, or what you may pass on under these terms, and say where it comes from.

Please be kind to each other. The [code of conduct](CODE_OF_CONDUCT.md) is short.
