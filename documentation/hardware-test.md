# Hardware test

The build PC has no graphics card, no fans and one monitor. Everything that touches real hardware is therefore checked by
hand with this list. Until every line for its hardware has passed once, the README and the release notes say that fans, power
and clocks are untested on a real card. Version 2.3.0 was published in that state.

The job **Trial** already checks on real, empty Windows machines, without anybody looking: installing over Release1.0 with
settings, games and undo kept; every tweak switched on, switched on again and undone, alone and all together; Game Boost
with a hard end of avgstef in the middle of a game; every page in the smallest window; a second start while avgstef sits in
the notification area; and hours of running. What is left for this list needs a graphics card, fans, a restart, a second
monitor or a real game.

Write down: date, avgstef version, graphics card, driver version, motherboard, Windows version, number of monitors.

**Before you start:** close games and other tuning tools (MSI Afterburner, Fan Control, NVIDIA app tuning). Save your work.
Stop at once and choose **Standard** if a fan stands still while the card is hot.

## 1. Installation and rights

- [ ] Run the setup over an older avgstef. It asks for administrator rights once.
- [ ] Settings, games and tweak undo are still there. Only one avgstef is listed in Windows' installed apps.
- [ ] Performance page: choose **Bring them back**. Windows asks once. The text changes to "come back when Windows starts".
- [ ] Task Scheduler shows one task in the folder `avgstef`.

## 2. Graphics card fan

- [ ] Fans, **Fixed**, 60%: the fan reaches about 60% within ten seconds.
- [ ] **Curve**, Quiet and Cool: the speed follows the dashed line while a game or the card test runs.
- [ ] **Automatic**: the manufacturer's control is back. A card with a zero-speed mode stops its fans again when cool.
- [ ] Close avgstef from the notification area: the manufacturer's control is back.

## 3. Power and clocks

- [ ] Power limit 80%: the watts under load go down to about 80%.
- [ ] Core +30 MHz, **Test and keep**: the test runs one minute and passes. Core clock under load is higher.
- [ ] **Back to normal**: power and clocks are the manufacturer's.

## 4. When something goes wrong

- [ ] With a fixed fan of 60% and +30 MHz in use, end `avgstef.exe` (the one with the window) in Task Manager. Within ten seconds the watchdog puts the fan and the clocks back.
- [ ] The same, but end **all** `avgstef.exe` at once, then start avgstef again as administrator: fan and clocks are back to normal before the profile is used again.
- [ ] Optional, only with everything saved: with +30 MHz in use, hold the power button until the PC is off. After the next start avgstef keeps normal clocks and asks **Was it the overclock?** Try all three answers, one crash each.

## 5. After a restart

- [ ] Choose a profile with a fan curve and a power limit, then restart Windows and sign in. avgstef starts without a question and the profile is in use.
- [ ] Shut down normally and start again: no question about an overclock appears.
- [ ] Start a game from avgstef now. In Task Manager, Details, column **Elevated**, the game says **No**.
- [ ] Double-click avgstef's shortcut while it runs in the notification area: its window opens.

## 6. Motherboard fans (optional driver)

- [ ] Install the driver from the Fans page. The fans appear with believable speeds.
- [ ] Check which entry is a water pump before you change anything. Leave pumps on **BIOS**.
- [ ] Set one case fan to Cool, then back to BIOS.
- [ ] Remove the driver. The fans go back to the BIOS.

## 7. Two monitors

- [ ] Run a borderless game on the second monitor. The overlay sits in the chosen corner there, and the crosshair is exactly in the middle.
- [ ] Repeat with a different display scale on the second monitor.
- [ ] Close the game: the overlay is back on the main monitor.

## 8. Games and anti-cheat

- [ ] Start a match in each game you play with avgstef running, the overlay on, and the motherboard driver **not** installed.
- [ ] FACEIT: start the anti-cheat with the driver installed and write down whether it complains. avgstef warns about it today; Fan Control's project says version 2.1.0 of the driver solved it.

## 9. New in 2.3

- [ ] Performance, Fans with a curve on a case fan. Start a clean match: the mainboard takes the fan over within two seconds, and it never stands still.
- [ ] End the clean match: the curve is back.
- [ ] Care, Check-up: the slot of the graphics card, Resizable BAR and the memory speed are right.
- [ ] Play for ten minutes with avgstef as administrator, once with **Count the frames of every session** on and once off. The average FPS of the FPS test differs by less than 3%.
- [ ] The FPS of the session report is within 3% of what the overlay showed.

## Results

| Date | Version | Hardware | Passed | Failed or not tested |
|---|---|---|---|---|
| | | | | |
