# Contributing

Ideas, reports and changes are welcome.

## Something does not work

Open an [issue](https://github.com/avgstef/control-center/issues/new/choose). In avgstef, **Settings, Create a report** writes a
text file without names, folders or games. Read it, then add it to the issue.

The most useful report at the moment: fans, power and clocks on a real NVIDIA card. The [hardware test](documentation/hardware-test.md)
lists what to try, and how to stop safely.

## Change the code

1. Run `build.cmd`. It builds avgstef and runs the tests.
2. Keep pull requests small, one topic each.
3. Every change to a PC must be shown first, confirmed, checked afterwards and reversible.
4. Never show invented readings, and never report success that was not checked.
5. Say what you could not test.

How the parts fit together: [Architecture](documentation/architecture.md). Every change is reviewed before it goes in, see the
[code signing policy](documentation/code-signing-policy.md).
