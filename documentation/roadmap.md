# Development roadmap

avgstef is developed in small releases. Each one has a gate that must hold before the next one starts.

| Release | Theme | Status |
|---|---|---|
| 1.0 to 1.3 | Foundation, software, optimization, recovery, personalization, updates, maintenance, gaming | Released on GitHub as 1.0 |
| 2.0, 2.1 | New design, games with real footage, overlay, fans, clocks, FPS test | Published with 2.3 |
| **2.2 Trust** | Safe hand-back of fans and clocks, start with Windows that really works, exact undo, honest tweak list, privacy list, version check | Published with 2.3. Open: the [hardware test](hardware-test.md) on a real NVIDIA card |
| **2.3 Remember, warn, explain** | Sessions with FPS, list of changes, trials, tweak check, lost speed, crashes, match check, alerts, search, seven areas, new design | Published. Open: the [hardware test](hardware-test.md) on a real PC |
| 2.4 Proof | FPS test that measures its own noise, one tweak tested and then kept or undone, evidence for every tweak, fan setup with pump protection, first steps by problem, check after updates, command line | Planned |
| 2.5 Insight | What caused a stutter, settings of a game measured one by one, high contrast | Planned |
| 3.0 Reach | Helper service so the window never needs administrator rights, AMD power and clocks, languages, shared profiles | Planned |

## Rules for every release

- Ask for administrator rights only when an operation needs them, and never silently. The start with Windows that has them is made only when the user chooses it.
- Read the current state, explain the change and its risks, save the originals, ask, apply, check, record.
- Never disable Defender, the Firewall, Windows Update or Windows' core protection as an optimization. Never force a restart.
- Never run commands from imported files.
- Never report success that was not verified, and never show invented readings.
- No buttons that do nothing.
- What was not tested on real hardware is said so.
