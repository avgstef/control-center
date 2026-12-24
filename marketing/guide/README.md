# The guide's videos

Each text file is one scene of a guide video: what the mouse does, and the sentence that is spoken over it. The workflow
`.github/workflows/guide.yml` films them from the real avgstef with a real mouse, on a PC with sample data
(`src/avgstef.App/Demo/FilmPc.cs`). `src/avgstef.App/Demo/GuideTour.cs` explains the steps.

- `draft` present: a quick run that takes one picture per sentence.
- `only`: names of the scenes to film, one per line. Without it, all of them.

The game footage and covers are those of [marketing/showcase](../showcase/README.md).
