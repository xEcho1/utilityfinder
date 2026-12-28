# UtilityFinder — CS2 utility lineup finder (design)

A CounterStrikeSharp plugin for **your own local CS2 server**. You mark where a nade
should land and the areas you're willing to throw from. The plugin then simulates
throws with the real engine physics and ranks the throws that work by:

1. **Timing.** Is the nade there in time for a round-start execute?
2. **Required precision.** How exact must the standing spot and the crosshair be?
3. **Complexity.** How hard is the throw technique?

There is no ML and no human-behaviour model. Precision is a purely geometric
measurement of how much error a throw tolerates. "Nade" below means any utility:
smoke, flash, HE, molotov/incendiary.

> Practice/offline use only. Anything that shows lineups during a live match is
> third-party assistance.

---

## 1. What changed vs. the first concept

| First concept | This design |
|---|---|
| ML model of human aim/position error, Monte-Carlo P(success) | **Removed.** Deterministic tolerance measurement: how far position and aim can drift before the nade misses |
| Generic "duration" | **Spawn-based round timing** for T and CT, checked against each nade type's purpose (smoke = before the LOS opens, flash/HE/molly = on CT arrival) |
| Web UI / offline batch | **In-game workflow** on a local server: mark target and throw areas, run the search, browse results |
| Text output | **Valve grenade annotation files** (the in-game lineup guides), so each result shows in-game the way the official lineups do |
| Search over the whole map | Search only inside the throw areas the user marks |

---

## 2. Components

```
CS2 dedicated server (local, sv_cheats 1)
 └─ Metamod:Source
     └─ CounterStrikeSharp
         └─ UtilityFinder plugin (C#, .NET 8)
             ├─ UI            chat commands, center-HUD menu, beam drawing
             ├─ Throw model   CS2 launch formula (hard-coded) + throw recorder
             ├─ Simulator     spawns real grenade projectiles, records results
             ├─ Search        coarse grid → refine around hits
             ├─ Tolerance     measures position/aim tolerance per hit
             ├─ Timing        nav-mesh pathing from spawns, LOS checks
             ├─ Ranker        filters by timing, scores precision + complexity
             └─ Exporter      writes Valve annotation files and setpos/setang
mapdata/<map>.*  (made by the launcher from the server's map files)
   nav.json     nav areas + connections
   tri.bin      collision triangles, used for LOS raycasts in C#
   spawns.json  info_player_terrorist / _counterterrorist
```

Two reasons the physics runs in the engine rather than a re-implementation:

- **Accuracy.** Bounces, molotov ground-contact rules, smoke-on-rest detonation and
  map collision are exactly what the game does.
- **Launch formula.** Only the launch (stance and aim → start position and velocity) is
  computed. It was pinned from recorded real throws and is exact (§4).

---

## 3. In-game workflow

**You never need to type a command.** Everything below can be reached through the
on-screen menu and its guided steps (§3b). The `!uf` commands (`css_uf` in the
console) are there only as a fallback and for binds.

**Ping is the main marking tool.** CS2's ping button (middle mouse by default)
already places a marker on any surface you look at, even far away. The plugin
listens for the `player_ping` game event and reads its world position. What a ping
does depends on the current **mode**:

| Mode | A ping… |
|---|---|
| `target` | First ping: the target point, drawn as a ring with the hit radius. Every further ping adds a point to a line (counts within the line's width); pinging the first point again closes it into an area (counts anywhere inside). R takes the last point back, hold E when done |
| `area` | Adds a corner to the throw area being drawn. Pinging the first corner again closes the polygon |
| `test` | Detonates a test nade of the current type exactly on the pinged point (see below) |
| `off` (default) | Ignored, so normal pings still work |

| Step | Command | What happens |
|---|---|---|
| Pick the nade | `!uf type smoke\|flash\|he\|molly` | Sets the grenade type to search for |
| Pick the side | `!uf side t\|ct` | Sets which side throws, which decides which spawns start the clock |
| **Target, option A (ping)** | `!uf target`, then ping | The pinged point becomes the target |
| **Target, option B (throw)** | `!uf target throw` | Throw the nade by hand. Where it detonates becomes the target |
| Target size | `!uf radius 48` | Hit radius in units (default depends on the nade type) |
| **Test the spot** | `!uf test`, then ping | Detonates a nade of the current type right on the pinged point, so you can check coverage (smoke), spread (molly) or blind angles (flash) before searching. `!uf test keep` also makes it the target. `!uf clear` removes all test utility |
| Throw areas | `!uf area`, then ping each corner. Ping the first corner (or `!uf area close`) to finish | Floor polygon, drawn with beams. Repeat for more areas. `!uf area undo` removes the last corner; `!uf area del <n>` deletes an area |
| Search | `!uf find` | Clears all live utility, then runs the search. Progress shows on the HUD |
| Browse | `!uf list`, `!uf show <n>` | Ranked list. `show` teleports you to the lineup, draws the aim point, and shows the guide and timings |
| Export | `!uf save` | Writes the selected lineups as an annotation file plus a `setpos/setang` text file |

**How the test detonation works:**
- **Smoke:** spawns a smoke projectile a few units above the point with zero
  velocity. It comes to rest and pops on the spot.
- **Molly:** spawns the projectile just above the floor, falling, so it bursts on
  ground contact.
- **HE and flash:** spawned on the point with the fuse shortened to about 0.1 s.

Every case uses the real projectile, so the result looks exactly like a thrown
nade.

**Ping details:**
- Area corners are snapped to the floor under the ping. A corner pinged on a wall
  is dropped vertically onto the floor below.
- The polygon's height is set by its floor points, so areas on stairs or ramps work.
- If you change the plugin's ping mode with a `!uf` command, a hint shows on the
  HUD so a stray ping doesn't move the target.

Targets and areas are saved per map in `utilityfinder/<map>.json`, so a session can be
reloaded.

### 3a. Flash target: viewpoints and a movable air point

A flash works best when it pops in front of the victim's crosshair, close to where
they're looking, with nothing blocking the line between them. So the user marks
**where the enemy stands and looks**, and the plugin suggests the air point.

**1. Mark viewpoints.** Use `!uf flash view` (repeat for several spots):
- Stand where an enemy would hold, aimed where they would look (a doorway, a
  common angle).
- Each command saves your eye position and view direction as a viewpoint.
- Viewpoints are drawn as a small eye marker with a line along the view direction.
- `!uf flash view del <n>` removes one.

**2. Suggested point.** After each change the plugin places the flash point P:
- **One viewpoint:** P sits on the crosshair line at a default distance (300
  units, configurable). It's pulled closer if geometry is in the way, so it
  always has LOS.
- **Several viewpoints:** P is the point that blinds the least blinded viewpoint
  the longest, out of all points that have LOS to every viewpoint. It's found by
  sampling around the average of the crosshair lines and tracing to each eye.
- **Shown in-game:** P is drawn as a glowing sprite. A beam runs to each
  viewpoint with the seconds its screen is fully white: green from 1 s, yellow
  below, orange when the flash only fades (0 s), red when something is in between.
  Beside each viewpoint: "view 1: fully white 1.8 s, gone after 4.8 s".

**How long a flash blinds** (`Sim/FlashBlind`). Measured with 86 real flashes around
a bot (`-uf_flash`, `Dev/FlashRun`), every one within 0.003 s of the formula:
- in all: `3 × (1 − distance / 3000) × k / 1.4` seconds;
- `k` = 2.5 up to 53° off the crosshair, 1.75 up to 72°, 1 up to 101°, 0.5 behind.
  The angle only matters in these steps;
- fully white while more than 3 s of that are left, then fading with `(left / 3)²`
  (read from the game client's code on disk, 2026-12-17).
- The Counter-Strike Wiki's table for CS:GO (1.88 / 4.87, 0.45 / 3.4, 0.08 / 1.95, 0.08 / 0.95 s) is this formula at
  about 270 u. It gives no distance, only that the time drops about evenly with it.

| Distance | ≤ 53°: white / in all | ≤ 72° | ≤ 101° | behind |
|---|---|---|---|---|
| 100 u | 2.2 / 5.2 s | 0.6 / 3.6 s | 0 / 2.1 s | 0 / 1.0 s |
| 300 u | 1.8 / 4.8 s | 0.4 / 3.4 s | 0 / 1.9 s | 0 / 1.0 s |
| 600 u | 1.3 / 4.3 s | 0 / 3.0 s | 0 / 1.7 s | 0 / 0.9 s |
| 1000 u | 0.6 / 3.6 s | 0 / 2.5 s | 0 / 1.4 s | 0 / 0.7 s |
| 1500 u | 0 / 2.7 s | 0 / 1.9 s | 0 / 1.1 s | 0 / 0.5 s |

**3. Move it.** `!uf flash move` puts you in edit mode:
- The point is attached to your crosshair at its current distance and follows
  your aim.
- Your player is frozen. **W/S** move the point farther or closer, **Space/Ctrl**
  raise or lower it, **E** confirms and **R** cancels.
- The LOS beams and the angle readout update live while you move it, so you see
  right away if a viewpoint loses sight of it.
- Other options:
  - Ping a surface and then `!uf flash up <units>` to lift the point straight up.
  - `!uf flash dist <units>` sets the distance numerically.

**4. Optional: your own team.** `!uf flash team` marks the throwing team's
positions, like viewpoints. The HUD then warns if P is in front of them too (a
team-flash). The search scores that as a penalty, not a hard fail.

**Flash hit test (§5).**
- The default is the "effect" test: every viewpoint is fully white for at least
  `FlashMinWhite` (default 1 s), or about as long as from P where P gives less.
- The stricter alternative is "within radius of P", default 64 units, in 3D.

Either way the results list how long each viewpoint is white, worked out from where
the flash really pops, and the rank drops by up to half for blinding lost against P:
within 64 units of P a wall can already hide the flash from a viewpoint.

The effect test fits the goal better. Many detonation points work as long as they
pop in view. The precision measurement (§6) uses the same test, so a flash that
stays in view across a wide range of aim scores as forgiving.

`!uf test` with a flash detonates a flash exactly at P, so you can check it from a
viewpoint.

**When a flash pops.** On the 104th tick after the throw (1.625 s), not at the nominal 1.5 s: measured with 21 engine
throws, one of them a copy of a real throw. `FastSim` stopped at 96 ticks until 2026-12-17, up to 80 units too early, so
flash searches missed lineups that exist.

**Nothing pops at P: the next best point** (`FlashPoints`, `Searcher.SearchFlash`).
- Every flash search starts with a scan (about 25 s): 120 spots, all directions in 6° steps, every technique and click.
  It records where flashes pop. If none pops within the target size + 128 units of P, the full search is skipped.
- When the search finds nothing, the pops are grouped into cells. A cell counts with at least 3 pops near it and one
  viewpoint blinded for 2 s in all (no viewpoints: LOS from P).
- Cost: distance to P + 80 units per second of white screen lost against P (a fading second counts a quarter), less for
  points many throws reach. The best 3 are kept, at least 128 units apart; the closest one is always among them.
- Lineups are searched for the first point that gives any, starting from the scan's own throws, and shown as the
  results. They must pop within the target size of that point, also in effect mode.
- Viewpoints are edited like the points of an area: "Enemy viewpoints: n" folds out Edit viewpoints and Delete all. While
  editing, tap E adds one where you stand and look, right click deletes the one the crosshair is on (its eye or its
  sign), R undoes, hold E is done. The weapon is blocked meanwhile.
- Viewpoints are named by the place they are in, as under the minimap, and a number among those in the same place
  ("Long Doors 2").
- The player's own point stays. The first line of the results says which point the lineups are for ("Flash point: next
  best #2, 180 u from yours"); selected, it folds out "Switch to #k" and "Switch to your own point", which switch and
  search again. All are marked in green with their distance.

### 3b. UI: menus, guided steps and explanations (no commands to remember)

**What CS2 offers.**
- **CS2's own scripting (`cs_script` / `point_script`):** Valve's TypeScript/JS
  scripting. It's built into a map in Hammer. Its on-screen text call
  (`DebugScreenText`) only works in dev environments. Custom Panorama HUDs
  appear to be possible only through a map's own HUD layout.
  ([API list](https://www.source2.wiki/Scripting/Counter-Strike%202/cs_script/functionList?game=cs2),
  [Valve wiki](https://developer.valvesoftware.com/wiki/Counter-Strike_2_Workshop_Tools/Scripting_API))
  - **Downside:** it needs a custom or recompiled map, so it wouldn't run as-is
    on the official Mirage/Inferno.
  - **Decision:** not the main UI. It could be tested later as an optional
    "practice map" variant with a nicer Panorama HUD.
- **CounterStrikeSharp, which works on any map:**
  - **`point_worldtext` entities:** text rendered in the 3D world, with colour,
    size and background. Placed in front of the camera and following the view,
    they act as an on-screen panel. Existing menu libraries do exactly this
    ([CS2ScreenMenuAPI](https://github.com/T3Marius/CS2ScreenMenuAPI)), and
    [WASDMenuAPI](https://github.com/nickj609/WASDMenuAPI) adds key navigation.
  - **Center HTML (`PrintToCenterHtml`):** a small HTML box at the centre-bottom
    of the screen, with colours and font sizes. Good for one-line hints and live
    numbers.
  - **World labels:** `point_worldtext` placed in the map next to markers, for
    example "Throw area 2", "Target", "View 1: 8°", "#3 · jumpthrow (L) · 87".
  - **Beams and sprites:** outlines, sightlines, aim points.

**Decision: build the whole UI in the plugin** from a screen menu, center hints,
world labels and beams. It then works on every map, official ones included,
with nothing to install on the client.

**Controls**
- The menu opens on its own when you join. After that, **hold E (use) for half a
  second** to open it from anywhere.
- **W/S** moves up and down (held: on by itself after 0.35 s, ten lines a second), **left click** selects,
  **right click** goes back one step, **R** closes. A/D and E no longer select.
- No mouse wheel: a server can't see it, only the weapon switch it causes. Reading
  that as scrolling was tried and removed: the weapon could not be switched back
  reliably, so one notch scrolled on every tick.
- Back goes the way you came (`MenuPath` in `UI/Menu.cs`): Continue and then Back is the main menu again; a step
  changed from the review goes back to the review; the menu reopened after a ping or with hold E keeps its way and the
  selected line. New results are opened with no way behind them: Back is the main menu. Whatever the menu was closed for (editing
  viewpoints or points, drawing an area, a name, moving the flash point, a test), hold E or finishing it opens the page
  it was left on, on the same line (`Resume`), not a fixed page. Only during a search does hold E open the main menu.
- Your movement is frozen while the menu is open and released when it closes, the way you moved before
  (`UI/MoveHold.cs`). Someone flying in noclip stays in noclip. Taking the move type away is not enough for them:
  the game still lets a player in the air fall and steer with W and S (measured with a bot, `Dev/NoclipRun`), so they
  also get no gravity and are kept in place.
- The menu captures these keys only while it's open, so normal play is
  unaffected.

**Menu layout**
```
UtilityFinder — de_mirage
 ▸ Results (12)
   Continue: "A-site window smoke"
   New lineup search   (guided; the current setup is saved first)
   Saved setups (3)
   Test utility here
   Settings (weights, radius, timing windows)
   Help / how it works
```

**Guided search (a wizard).** Each step shows a short explanation panel and only
the choices relevant right now. The center hint shows what to do with your hands
next.

| Step | Panel says (short) | You do |
|---|---|---|
| 1 Nade type | "Which utility?" Smoke / Flash / HE / Molly | Select |
| 2 Side | "Who throws it?" T / CT, with a note that this picks the spawn timing | Select |
| 3 Target | Smoke, HE, molly: "Ping where it should land — or throw one there." Flash: "Stand where the enemy holds and aim where they look, then press E. Add more spots, or continue." | Ping / throw / E |
| 3 (same page) | What is marked comes first: its line (Edit points, Close/Open, Delete), "Target size: 24 u · set by ping" (ping where the edge should be; R undoes, hold E is done), "Pop one on the target"; then Ping a new target, Throw one there, Next (where the selection starts) | Select / ping |
| 4 Throw areas | "Ping the corners of an area you'd throw from. Ping the first corner again to close it." A live counter shows the corners. Each area folds out: Edit corners, Delete this area. Pinging a spawn marker chooses that spawn instead; "Spawns" folds out Choose by ping, All, None | Ping |
| 5 Review | Summary: type, target, areas, timing setup, what counts. A **Start search** button. "What matters" folds out timing, precision, simplicity, easy to recreate: each high / normal / low / off (select goes round), per setup (`SearchSetup.Importance`), scaling the settings' weights ×2 / ×1 / ×0.5 / ×0 (`Ranker.Weighted`); one stays on. Mid-round utility: timing off. Results of the setup are ranked again at once | Select |
| 6 Searching | What is being tested. Whether it *calculates* (no grenades fly) or *throws* real ones. **R** shows or hides the numbers in the floating text: round and its spots, different spots tried, throws calculated, lineups that hit, real grenades, lineups confirmed (`Search/SearchStatus.cs`); hold E is the menu, with the same numbers | Wait |
| 7 Results | Ranked list (below) | Browse |

**Editing outlines.** Throw areas and target lines and areas can be changed point by point (`Model/AreaEdit.cs`). "Edit
points" (one choice for both): a ping adds a point, into the side the outline has to bend least for, not crossing itself;
a line can also get longer at either end. Right click deletes the point the crosshair is on (within 6°, so also one in a
wall); the points have numbers meanwhile, an area keeps 3. Each number is placed where the player editing can see
it (`Ground.Seen`): the nearest place their eye sees, first straight above the point (over a box in between, out of a
crate the corner was pinged into), then around it toward the player, up to 96 u away, with room for the number; a thin pole
goes down to the point. Placed again every 40 u the player moves, and as soon as one is hidden. What hides it is what stops
bullets or players (`Ui.Walls`): the wall beside the garage at T Spawn is drawn, but only in the player collision. A point
inside a wall or under the floor is drawn, with its number, in front of the wall on the side where players walk
(`Ground.Open`, judged from the nav mesh, not from the player, who may be flying in the wall); the search keeps the real
point. A ping on a wall is a hair inside it: it is first moved back toward the one who pinged (`Ground.Before`), else the
floor below it is the one behind the wall. To try a point: `fastsim numberwhy x y z`. Right click goes by the point or its number, whichever the
crosshair is closer to. The target's line
"Target area: 5 points" (any target, a single point too: it becomes a line) is on top of step 3 and folds out Edit
points, Open/Close the area, Delete the target. The weapon is blocked so right click doesn't stab or
throw. R undoes, hold E is done. Ends that aren't joined are marked: a larger red double ring with "open end" for a throw area not closed,
the same in yellow on a target line while it is drawn or edited. A corner pinged on a wall goes to the floor below it, a
little away from the wall; a corner mark that would be in a wall or under a box stands beside it with a line to the
real place (`Draw.Corner`).

**Saved setups keep their results.** Each saved setup folds out Load it and Delete it; delete asks a second select
(moving away cancels it) and removes its lineups too. Saving a setup (review page) keeps its lineups too, and every later search with a
saved setup replaces them (`MapSession.Kept`, by setup id). Loading a saved setup brings its lineups back as the results;
results of a setup that was never saved are saved with it first, so loading another one loses nothing. The saved list
shows how many lineups each has.

**Results screen.** One line per lineup, for example
`○ #1 Crouched jumpthrow (L) · P82 · +1.4s · 44`. Moving onto a line folds it out (▾) with three indented choices:
Show/Hide (● green when on; any number can be on), Go to the spot, More about it. How it is thrown is in the floating text of
Show/Hide only. Lines that fold out are a
`MenuHead`; only the one the selection is in shows its choices. Coming into one with W from below lands on its first choice
(Show), as coming down does (`Html.Up`). The box doesn't grow, so what is shown is measured
(`Html.Window`): 6.5 small lines, 5.5 under the pictures, a line that wraps counting twice, and an open result is always
shown with all three choices (a fourth one pushed names that wrap out of the box, 2026-12-22; if it is ever too much again, the
choices scroll and the name stays). The open line stays small (bright, ▾) and the selected choice is a size larger; a selected
line is larger only up to its first " · ", so the numbers after it don't wrap. ▲ and ▼ share the title and key lines.
The box itself can't be made wider: its width is the game's. After the lineups: Show all, Hide all, Save all.
Results come from different places where there are any (`Ranker.Spread`, spots under 64 u apart are one place): the
engine check and the precision check get the candidates in turns, the best of each place first, so one long wall with a
dozen good aims doesn't take all 15 measurements; and the list shows at most two lineups of one place before every
other place had its best. When the lineups still stand at fewer than `MinPlaces` (4) places, the search goes on in steps
(`Searcher.MorePlaces`), each with up to 240 spots, none within 64 u of a place that already has lineups: corner and wall
spots the first pass had no room for (more than `MaxSpots`), then corners and walls up to `NearOutline` (128 u) outside
the outline and in plain view of it ("just outside your area" in the result; an outline drawn from corner to corner easily
cuts off the wall beside it), then open spots. Corner and wall lineups are ranked together, open ones listed after them.
Seen 2026-12-18: T Start → Under A gave five lineups within 32 u on one wall and one elsewhere. "More about it" has only what the list doesn't: the explanation at the spot,
markers, guide gap, why this rank, save to guides.
**Throwing it from the spot** is done in the world, not in the menu: away from the spots, the crosshair within 4° of a shown
one (also through walls) puts a sign over it, "Tap E: throw it from here" (`Ui.UpdateThrowSign`, `LineupMatch.AimedAt`). A real
grenade (the game's physics, it pops as usual) is launched from there as the throw model says, while the player stays where
they are and watches. Lineups on one spot take turns: the sign lists all of them
with technique and click, the next one between "> <" (`LineupText.ThrowSign`). The sign hangs on the line to the spot, close to the eye, so no wall hides
it. On a spot E stays the explanation; in a buy zone the buy menu that E opens is closed again. Above the results,
**Rethrow my last grenade** throws the player's own last grenade again from its recorded launch (per player, so friends
each rethrow their own); with none recorded yet (after a reload) it falls back to the game's `sv_rethrow_last_grenade`,
which throws the server's last grenade, anyone's. Neither while a search runs.

- On a spot only that lineup's flight path is drawn (`Ui.PathIsUp`); away from them, those of all shown ones.
- Every shown lineup has a ring on its spot, its flight path and its landing. Its number stands on a thin pole in the
  ring, 10 u above the floor (`Ground.Pins`): spots closer than 40 u get their numbers one above the other, the same
  spot one pole with all its numbers, and the one marked last is white. A spot is where a player can stand, so the
  number has room there; signs never go into walls (`Ground.Place`). How the throw goes is in the menu and the hint, not
  on the sign. Not on the spot the player is on: it would stand between the eye and the floor mark. Aim and floor
  markers are drawn for one only: the one the player is on.
- Markers switched off (R) stay off for that spot only: they return 48 u away from it (later for running throws), when
  another lineup is switched on, and with new results. "Areas only" is a choice and stays. The flight path goes with the
  areas: R shows rings + areas + path, areas + path, nothing.
- The game can't say which lineup the player means, but the player shows it (`UI/LineupMatch.cs`): the
  nearest spot, then the aim, then crouching or not. A throw is matched to a lineup the same way, with
  the technique it was really made with. Chat then says hit or miss, and a new grenade is given.
- The hint box doesn't grow with its text: five lines fit under the pictures (`Html.HintLines` estimates them, a check
  goes through every throw). The keys share one line, and "Hold E for the menu" is left out when it gets tight.
- The hint box shows where to aim first (the big crosshair's marks), then the lineup's steps (`LineupText.Hint`), with
  the keywords bold (CROUCH, JUMPTHROW, RUN, ...), under a picture of the throw. `HintIcons: false` in the config turns
  all pictures off.
- Each throw is one picture drawn by the user (`UI/Icons/<movement>_<left|right|both>.png`: figure, keys, mouse with the
  buttons orange), 36 px high: at 1080p the box shows pictures pixel by pixel. Aimed crouched but thrown standing, the
  `crouch_aim` figure comes before it.
- They are the plugin's own PNGs (`UI/Icons`, built into the dll), served by a small web
  server in the plugin (`UI/IconServer.cs`, TCP 27085 or any free port). It answers only addresses of players
  on the server and gives out only these pictures. It takes other PCs only if the game server does (no
  `+ip 127.0.0.1`); each friend gets the address under which their PC reaches this one. Whether the game loads
  http pictures in the hint box is found out per player with an invisible test picture. The game keeps pictures until it is
  closed, so that one gets a new address with every plugin start and the others one with a hash of their content (before
  2026-12-27 a plugin reload left players with the game's own pictures). Until it is fetched
  they see the game's own SVG files, written as the game's texts write them (`<img src='file://{images}/...svg'>`):
  figure = stand, one or two arrows = walk or run, arrow down = crouch, wing + grenade = jumpthrow, mouse buttons. `OwnIcons: false` turns it off.
  Seen working in the game on this PC (2026-12-17).
- Friends on the internet come over Steam's relay, which carries only the game: their PC can't reach this web server. CS2 loads
  pictures only from its own files or from http(s) addresses (no `data:` pictures). So they get them from a folder on the web:
  setting `IconUrl`, by default `icons_web/` of the GitHub repository (name + hash of the content). After changing
  a picture, run the checks with `icons-web icons_web` and push; keep the old files, older versions of the plugin ask for them. The plugin fetches all of them at the start and uses
  the folder only if every file is the same as its own; otherwise friends see the game's own pictures.

**Names of setups** (`Model/SetupName.cs`)
- A setup is called after where it is thrown from and where it lands: "Outside Long → Mid Doors". The places are
  the ones the game shows under the radar, from the map's own volumes (`env_cs_place`) and the game's English
  texts, exported to `<map>.places.json` by the map tool. Between two places the nearest one counts.
- Setups with the same places are numbered. Each has an id, so saving replaces its own older version only (before,
  any setup with the same name was replaced).
- **Rename it** on the review page: the next chat line is the name and isn't sent to the others. Also `css_uf name
  <text>`; without text the automatic name comes back.

**Friends on the server**
- Shown lineups, rings, signs, menu text and readout belong to one player: their layers are named
  `p<slot>:...`, and the `CheckTransmit` listener leaves them out of what the others are sent.
- Shared by everyone: the setup (target, throw areas) with its outlines, the results and a running search.
- One player leads (`UI/Lead.cs`). Only they set the target and areas, start or stop searches, load saved
  setups, change the map and settings, clear utility and save guides, in the menu as well as with `css_uf`
  commands. That is the host: whoever plays from the PC the server runs on. The host can hand it over in the
  menu (**Who leads**, shown once a second player is there), in chat (`css_uf lead <name>`) or from the server
  console without playing, and take it back any time. The choice lasts over map changes until the plugin or
  server restarts; while the chosen player is away, the host leads.
- Results remember the setup they were found with (`MapSession.Found`), so friends can go on practising them
  while the lead prepares the next search.
- By default `sv_lan 1` is set, so friends can join from the home network only.
- **Over the internet** (launcher switch, 2026-12-28): `sv_lan 0`, a random password, `net_p2p_listen_dedicated 1`. Friends connect to
  the server's Steam id over Valve's relay: no port forwarding. `net_option P2P_Transport_ICE_Enable 0` keeps the server from
  handing out this PC's addresses. The launcher reads the id from the A2S_INFO reply: `[A:1:x:y]`, new with every start.
  - `sv_lan` has to be 0 in the config files too: when it changes after the start, the server logs on again and closes its ports.
  - `CreateListenSocketP2P` in `gameinfo_branchspecific.gi`, which guides ask for, makes no difference (tested with none, 1 and
    2): the launcher no longer adds it and takes out the one it once added.
  - 2026-12-28: a friend timed out (error 5003) at the user's server, which ran with a login token; a test client did too. Servers
    without a token answered that client every time. Cause not proven. The launcher no longer takes a token. Attempts are logged in
    `csgo/addons/metamod/uf_connections.log` (where CS2 puts it); the launcher takes the password out of it when the server stops.
  - Without the token the same friend joined over the relay that evening and played: Steam's note "without a token, LAN only"
    doesn't hold for the relay. The lead was handed over to them as well.
  - A relay player's address reads `[U:1:x]:0`, not an IP: they are known by Steam id, are never the host, and get the throw icons from the web (`IconUrl`).

- The whole explanation is a sign beside the spot (tap E there, or in the menu), turned at least 45° away
  from the throw so it never covers the aim.
- The reference edges are not drawn: players see them better without an overlay.
- **More about #n:** go to the spot, rush test, why this rank, save to guides. The explanation and the markers are on E and R at the
  spot. The guide gap is in Settings, for everybody (it is each player's own; the lead's is kept in the config).

**Lines and signs in the world** (`Render/Ground.cs`)
- Outlines follow the ground: every 3 u the floor is looked up, so lines climb boxes and steps. Their
  corners get a small ring with a post, the lines between them are thin. Target outlines stay flat where
  the floor drops more than 12 u, because targets can be ledges 8 u deep.
- Signs turn to the viewer, so they need room all around. Each one is moved up to 43 u to where there is
  most room and made smaller if that is still not enough. They keep their size on screen.
- The menu's floating text stands on the game's own see-through grey three times over (two copies of the text just behind
  it), which leaves 4% of the world. The other boxes (blue, black, see-through) went on 2026-12-18.
  **Never draw a material that was not announced at map load**: the client shuts down with "attempting to render with error
  material". It happened 2026-12-18, when a build with a new material was installed while the map ran.
- The menu's floating text wraps wider and smaller when it is long, so it stays below the top of the
  screen.

**Help everywhere.**
- Every menu has a **"?"** entry, a two- or three-line explanation of that
  screen.
- Selecting a score in the results opens a short explainer: what precision means,
  how timing is worked out.
- The first time you use a feature, a one-time tip appears. You can switch these
  off in Settings.

**Notes**
- Menu text is kept short because `point_worldtext` panels are small. Longer
  explanations go in the "?" page.
- To verify: the screen panel stays readable at different resolutions and FOVs.
  The menu libraries handle this, but it needs a test.
- To verify: the server sees "hold E" reliably even when there's nothing to use.

**Ping position (checked).** CounterStrikeSharp exposes the `player_ping` game
event as `EventPlayerPing`. It has `Userid`, `X`, `Y`, `Z` (world position of the
ping), `Entityid` (the entity pinged, if any) and `Urgent`.
([API docs](https://docs.cssharp.dev/api/CounterStrikeSharp.API.Core.EventPlayerPing.html))
Pings can be sent at any time, including with a nade in hand.

Still to test on the server: that the event fires for every ping. If it doesn't,
the fallback is to read the position of the ping marker entity the game spawns.

**Exception: flashbangs.** Pings stick to surfaces, but a good flash pops in mid-air.
Flash targets therefore use their own method (§3a).

---

## 4. Throw model (hard-coded, no calibration)

The search needs to know where a nade starts and how fast it goes, from the player's stance, aim
and click. This is fixed game code, so it was pinned once from recorded real throws and is hard-coded
in `ThrowModel`. Users never calibrate.

**The formula** (pinned 2026-12-13 from 39 throws on de_mirage):

```
start    = eye + (0, 0, 12·strength − 12) + forward · 16
velocity = forward · 675 · (0.7·strength + 0.3) + playerVelocity · 1.25
```

- `forward` uses the Source pitch remap (`AdjustPitch`): aiming level throws 10° up.
- `strength` is 1 for left click, 0.5 for both, 0 for right click.
- This is the CS:GO formula unchanged. It reproduces every throw on the ground or falling to 0.00 u/s.

**The CS2 jumpthrow rule (latch).** 0.1 s after a jump, the game caches the player's eye position and
velocity. The upward speed at that point is 298.868 − 800 × 0.1 = **218.868 u/s**, and 3.125 more when
crouched. A grenade built while that snapshot is at most **0.2 s** old uses it instead of the live
state. So a jumpthrow lands the same whenever in the window it is released. The grenade is built
0.1 s (7 ticks) after the release.

Our throws confirm this to 0.01 u/s: 218.86 measured, 221.99 crouched, rewound 0.190 s after the latch
but not 0.238 s after. The window and constants come from
[Memorin's write-up](https://memorin.app/mechanics/jump-throw), which reverse-engineered them from CS2
server build 1.41.6.8 and verified them against demos in July 2026. This fits Valve's "improved
consistency of grenade jump throws" (May 2026). When the player steers in the air, the plugin reads
the latch state from its recorded per-tick movement.

**Guard.** Every real throw is still recorded in `data/throws.jsonl`, with the error against the
formula, and logged as `[UF throw]`. If a CS2 update changes throwing, the errors jump.
Until 2026-12-22 a throw from the ground could not be written (its time since the jump is NaN, which JSON refuses).

The flight after launch needs no model. Candidates are real projectiles spawned with the computed
start state (verified exact against real throws, §13).

---

## 5. Search

**Reference search (default, 2026-12-14).** Finds lineups a player can recreate, including bank
shots with any number of bounces:
1. **Spots** (`Search/Spots.cs`). The player is an axis-aligned box of ±16 u, so walking into a
   corner gives one exact spot. Every 8 u sample is pushed into the walls along both axes. Kept:
   *corners* (two walls), *wall ends* (box flush with where a wall stops), *walls* (pinned on one
   axis), then a *free* grid at GridStep/2 where the player box fits. Up to `MaxSpots` per area.
   A wall is vertical, square to the box within 20° and touches it low and high, so stairs, ramps
   and diagonal walls don't count.
   Corner, wall-end and wall spots are searched first; free spots only when those give no lineup
   (`AlwaysUseFreeSpots` to always include them).
   A wall must cover the middle of the box side and one edge (a wall the box only grazes with a
   corner can't be felt). Anchored spots must not cut into anything, box corners included
   (`SpotFinder.Fits` with 0.5 u slack), or the teleport leaves the player stuck. A wall spot
   that can't slide 3 u along the wall either way (a slanted wall, a step in the wall) counts as
   a corner. Spots use the player collision (`<map>.player.tri`, player clips included), so a
   spot sits where the player really stops against an invisible clip (Mirage T spawn: a clip
   8 u in front of the slanted wall; the spot moved from y -1192 to -1200, the user stood at -1200.5).
2a. **Moving throws** are lined up standing on the spot; the player then runs or walks straight
   without touching the mouse and throws the moment the crosshair crosses an edge
   (`RefScreen.ReleaseCues`: as the eye moves forward, the crosshair passes onto or off the sky,
   over the edge of a nearer surface, or across a crease; found every 1 u from 2 to 32 u, then
   every 2 u to 220 u, and refined by bisection; edges more than 1200 u away are too slow to
   time). The release distance is that cue, not a fixed run-up, and the scan re-solves the aim
   until aim and cue agree, from three starts: the first edge after setting off (an early release),
   the edge nearest the usual 100 u run-up, and the one nearest 170 u. The run-up must be clear for the whole player
   box (`PathClear`).
   - **Speed-up** (`ThrowModel.TakeoffSpeed`): from standing still the player is not at full
     speed. Source ground movement at 64 tick (friction 5.2, stop speed 80, accelerate 5.5,
     shift-walk easing into its goal speed): walking reaches 21, 36, 50, 65, 79, 94, 107, 120,
     127.4 u/s on ticks 1–9, full speed after about 11 u. A release at 2 u is at ~65 u/s. The
     user's "shift-walk and let go almost at once" smoke (2026-12-14, 69 u/s at release) fits this.
     `[UF speedup]` logs each real moving jumpthrow from a standstill next to the model, to check it.
   - **Jump latch**: a jumpthrow uses the player 0.1 s after the jump, so the launch point is
     `speed × 0.1` further along than where the jump was pressed (`ThrowModel.LatchTravel`).
   - **Release line**: `RefScreen.EdgeLine` traces the crossed edge around the crosshair as seen
     from the release eye (48 directions on a small circle, bisected where the view changes from
     "before" to "after"); drawn orange in game with its note, plus a mark across the run path
     where to jump, labelled with the distance and speed.
   - These early releases are very sensitive: on the 12:07 smoke, releasing at 2 u lands 73 u
     from the target, at 4 u 1761 u (a different bounce). The robustness check usually rejects
     them; they survive only where a visible edge makes the timing repeatable.
2. **Aim references** (`MapData/MapFeatures.cs`, `Search/AimRefs.cs`). Sharp edges of the
   collision mesh: faces that meet at 25° or more, and open mesh borders. For each spot's eye,
   the edges in a ±`AimConeYaw` cone are traced for visibility, then sorted into:
   - *sky edges*: one side is the sky;
   - *outlines*: depth jumps behind them;
   - *creases*.

   Candidate aims are corners (two visible edges meeting at 30° or more on screen), visible
   crossings, and points where two edges meet when extended (at most 6°, at most 1.5× their visible
   length; computed exactly as the intersection of the two view planes). Textures are not in the
   collision data; they come from the `.look` file, see *Texture details* below.
2b. **Aim scan** (`AimScan`). Geometry references rarely line up with a hit from a wall spot, so
   every aim is also scanned: a 2° grid over ±`ScanYaw` around the target and pitch −80…12, in the
   point sim. Samples landing within 300 u seed a Gauss-Newton solve on the landing point (point sim
   until within 0.6× the radius, then the hull sim). Up to 10 seeds each for flat arcs and for high
   ones (over 35° up): the many high ones would crowd out the flat, forgiving lineups. A hit gets the surface under the crosshair as
   its aim point (`RefKind.Surface`): the player picks a texture detail there. After the engine
   confirms it, the outline of all aims that still land (16 directions, 0.05° steps, up to 1.5°) is
   drawn on the surface in game, so any stone joint or panel corner inside it works. The point
   itself is then moved onto a clear texture detail, see *Texture details*.
   **Narrow targets** (a ledge, the top of a door). The aims that land are a fraction of a degree wide, and
   a hair beside them the grenade drops off and ends far away: the 2° grid steps over them. So every
   coarse throw that *passes* within 130 u of the target is looked at again on a 0.5° grid, and where that
   passes within 48 u, on a 0.125° grid with the hull sim (the point sim slips off ledges where the 4 u
   wide grenade stays). One aim per patch of landing aims is kept, the one with the most landing
   neighbours. Dust2 mid doors, 8 u target: 0 → 171 candidates from wall and corner spots.

   **Aims on things without collision.** The surface under the crosshair is the nearer of the sight mesh
   and the visible surfaces from the `.look` file, so a hanging lamp or a sign counts as an aim point
   ("object") instead of the sky behind it.

   **Target shapes** (`Model/TargetShape.cs`). A target is a point with a radius, a line with a width, or
   a closed outline. The shape alone decides what counts as a hit (areas: inside the outline or up to 6 u
   beside it, from 24 u below its lowest corner to 64 u above its highest) and gives up to 9 goals that the coarse scan and
   the solver steer to, so a lineup may land anywhere on the shape. Flash targets are always points.
   With several goals the narrow-target search looks around 40 passing throws per arc instead of 8 (else
   good ones are crowded out), so lines and areas take about a third longer.

   **Room to jump** (`SpotFinder.JumpClear`). A jumpthrow needs the player to rise freely until the
   grenade is built, 0.2 s after takeoff: 46 u. The player box is swept up against the player collision,
   which includes invisible clips. The run-up is checked by moving the player box itself (`RefScreen.PathClear`). Until
   2026-12-18 it was rays along both sides of the run; next to a wall the outer ray of a slanted run starts behind the
   wall, so runs into it passed (Cache, (2716, -398) at yaw -171) and free ones away from it were dropped (3,077 of 20,000
   random runs from Cache spots, 4,102 on Mirage, 229 on Dust2; the box outline confirms all of them). The live readout says
   "A WALL STOPS THE RUN". The run-up also needs room to spare (`RefScreen.PathRoom`, 2026-12-27): nothing ahead may catch a
   player who runs 1.5 degrees askew or starts 2 u further along the wall; where they touch something they can't be off.
   Walls they go along or away from don't count. Before, a run passed a block's corner on Cache with 0.03 u to spare, and
   the user got stuck on it. The live readout and the green area use the exact box (`PathCaught`). Dust2: the lamp over the tires at mid has a clip box 4 u above the
   player's head. Blocked spots get no jumpthrows, only standing throws.

   **Corners between two samples** (`SpotFinder.Stops`): walls are sampled every 8 u, and a corner used to be noticed only
   when a sample was within 3 u of it or its second wall covered the middle of the box. Now the box slides along the wall
   to the next sample, as a sweep, and wherever something facing it (within 50°) stops it is a corner, also when that is only
   the edge of a crate catching one end of the box. The user's throw of 2026-12-18 from (222.7, -88.0): along a pallet until
   the tall crate stops them. Missed before, result #4 of the same search after.
   **Simple before clever** (`Ranker.HarderWay`, 2026-12-18): a corner's best lineup may need a crouch where standing does nearly
   as well. The simplest way of each corner is measured too, and the harder one (same place, aim within 2°) is dropped unless it
   scores 5 points or 15 points of precision more.
   **Long upright lines** (`DetailFinder.Uprights`): the big crosshair's upright line can be laid on a wall edge, a pipe, a crack or
   a strip of plaster, at least 3° long. What is upright in the world keeps one bearing at every height, so bearings are compared
   piece by piece. The limit for faint ones is set on one user throw. They pair with a line at the aim, such as a wire
   (`Guides(alone: false)`), and the pair is only used when the throw leaves room for error.
   Example, from (222.7, -88.0): the wire in the sky for the height, the long line below the aim for left and right, at
   -40.03/67.97, standing. The scratch the user circled (yaw 67.73) is seen too and ranks below it: one pixel wide, 2° long.
   **Thin lines** (a scratch, a crack) are compared with what is right beside them, at two samples per pixel, and may be as
   short as 1.5° when clear. A line that is only a change of shade, without an outline, counts for 0.8.
   **Colours of blended walls** (`MapLook.Shade`). Materials with `F_FANCY_BLENDING` 2 take the softness of the border from
   `g_flBlendSoftness`, not from the red channel; read wrongly, plaster got edges the game doesn't show. Checked against the
   user's screenshot. Textures are kept up to 2048 pixels, or scratches blur away; a look file is 20 to 105 MB.
   **Marks one can't mix up** (`DetailFinder.Lookalikes`, `Unique`). The view around a mark is compared with itself, shifted up
   to 4°: how many places look alike (battlement teeth), and how much of what surrounds it changes as strongly as the mark
   (a roof full of bars). Both lower its worth. A tooth of the long house has 8 to 9 lookalikes, the end of the black groove 1.2.
   **Tips of tick marks** (`DetailFinder.AtTicks`): where the middle of no tick mark is on something good, their ends are tried
   ("-2y mark's right tip on the dark mark"). Looking at one tick casts thousands of rays, so the outline search
   casts them only where it needs them; `AtTicks` is the costliest part of a search (measured 2026-12-18).
   **What counts as a wall** (`SpotFinder.Gap`): anything vertical that is higher than the 18 u the game lets a
   player step up (`sv_stepsize`, read from the server), measured from where the player stands, and that stops a crouching
   player too. Ledges, crates and cars count, stairs don't: each next step is low enough. Any direction counts. The player's
   box never turns, so a wall is at most 45° off one of its sides (the code allows 50° for rounding); an angled one touches
   the box with one edge and holds the player at the same distance;
   alone it is no corner, though it stops the box both ways. Until 2026-12-18 the "does it touch" test wanted the whole side
   flush: walls more than about 2° off the map's grid got no spots at all, nor did cars and crates lower than the head. In
   the T Start → Under A search that hid the car, two crates and most of the east wall, and the search fell back to open floor.
   To see what is found: `fastsim spotmap <session.json> <out.ppm> 8`, `fastsim spots`, `fastsim spotwhy` (Checks project).
   Aims from one spot: `fastsim aimwhy <session.json> x y z pitch yaw` (`UF_TICKS=1`: what each tick mark offers; `UF_COLS`,
   `UF_AT`: the colours there). What the readout says of one throw: `fastsim check <map.tri> x y z pitch yaw tech click tx ty tz r`.
   A running path: `fastsim path <map> x y z x y z`. A material's textures: `MapTool mat`.
   **Spawns** (`SpotKind.Spawn`) are exact places like a corner, with nothing to line up but the crosshair.
   **Wall spots** are 24 u apart, and closer (16, 8, 4 u) until there are 120: a small throw area is
   searched thoroughly, since narrow targets are only hit from a few units of wall.

   **Fixed both ways** (`RefScreen.FitToWall`). A wall fixes the player one way only; on a narrow target
   a few units along it decide between hit and miss. Edges underfoot fix the other way
   (`DetailFinder.EdgesUnderfoot`): what the crosshair rests on looking straight down (89 degrees) while
   sliding along the wall, kept when an outline or colour line runs across for 8 u. Loose marks don't
   count; stairs count less (each step looks like the next). Each wall lineup is moved up to 8 u to such
   an edge (on it, or 0.5 u to either side) and its aim solved again. It is also moved up to 6 u, in 0.5 u
   steps, to where a clear corner near the aim can be aimed at directly. Findability of the spot: corner
   100, wall with edge 65-100, wall end 80, bare wall 25. User's example (2026-12-17): tire rim underfoot,
   aim at the corner of a tarp.

   **Corners of outlines** (`DetailFinder.OutlineCorners`). Two rings (0.14 and 0.3 degrees) around a point
   must be crossed by the same outlines in the same directions, bent by at least 26 degrees. Finds blunt
   corners the texture detector misses; followed while the spot moves, since a corner between two things
   at different depths moves with the eye.

   **Crouched jumpthrows.** Launch measured on 2026-12-17: eye 46 u, upward speed at the latch 221.993
   instead of 218.868 u/s, 0.31 u higher. Reproduces the recorded throw to 0.01 u/s.

   **Crouched aims.** Standing up doesn't change the view angles, so the crosshair can be lined up
   crouched (eye 46 u above the feet instead of 64) and the throw made standing. Every landing aim is
   also looked at from the crouched eye, where other things are behind the crosshair. Such a lineup
   costs 15 complexity points, and is dropped when it is plain and the same throw has a standing aim.

   **Aims in line with an edge** (`DetailFinder.Guides`). Where the landing aims form a narrow strip, one
   line along the strip is enough: an vertical post fixes the yaw, and the pitch has room. Edges count
   when they run straight (found separately at several places along the line), either through the aim or,
   for vertical and horizontal ones, ending up to about 1.5° away from it. Only tried when no point will do.

   **Texture details** (`TextureDetails`, `Search/DetailFinder.cs`, `MapData/MapLook.cs`). The map's
   visible surfaces and colour textures (`<map>.look`) are loaded within 1500 u of the throw areas for
   the length of one search. Between the pre-screen and the engine confirmation, the 240 best
   surface aims (at most 12 per spot) are looked at as the player sees them, one sample per 1080p
   pixel over the aim outline:
   - *Aim point*: the point must change in both directions (a straight line fixes only one), contrast
     with its surroundings, and not have lookalikes nearby (bricks, pebbles). The aim moves there and
     the throw is simulated again; it stays only if it still lands with at least 60% of the room it
     had. Without a clear detail the aim is kept, named "plain wall, no clear detail" and ranks low.
   - *Floor point*: only for open spots (no wall within 3 u of the player box). The spot moves so that
     the crosshair rests on a floor detail inside the standing area when looking straight down (89°
     is the limit, so it rests 1.1 u ahead of the feet). Corner, wall-end and wall spots never get one.
   - *Release lines*: painted and mortar lines the crosshair crosses in the first 48 u of a run are
     release cues like the map's edges; they must continue half a degree to both sides.

   Limits: no lighting or shadows, so a detail in a dark corner counts like one in the sun; decals the
   game places at run time and props without a static mesh are not in it. Without the `.look` file the
   search works as before, with the surface under the crosshair as the aim point.
   The same is done for the feet (`RefScreen.PosWindow`): 16 directions around the spot, 0.5 u
   steps up to 24 u, aiming at the marked point from each shifted spot (the texture detail stays
   put, so the angles change), a moving throw keeping its run-up; stopped by a miss or a wall.
   Drawn as a green floor outline with a ring in the middle; looking straight down, the crosshair is
   where the feet are. Both outlines are only a guide: aim and spot depend on each other, so they can't
   say whether a throw lands (right for 7 of 13 recorded throws). The readout above the crosshair
   simulates instead (`Sim/ThrowCheck.cs`): 25 throws from where the player stands and aims now, varied by
   0.03° and 0.06° in aim and 0.12 u in position. Jumpthrows also get the launch variation of the server's clock (below).
   At least 90% land: LANDS; at least 35%: RISKY; below:
   MISSES. Against the 37 Dust2 smokes of 2026-12-17: LANDS 4 of 4 landed, RISKY 17 of 23, MISSES none of 10.
   About 10 ms on a background thread, only after the player moved, and on through the jump of a
   jumpthrow with the place it started from. Each real throw logs what the readout said (`[UF throw] the readout said`).
   It is world text, not the center hint: the hint box flashes white when its text changes often.
3. **Pre-screen** (`Search/RefScreen.cs`, `Sim/FastSim.cs`). Every reference × technique × click is
   thrown in FastSim, managed grenade physics on the collision mesh. Aims are exact: the throw goes
   where the crosshair is on the reference. Hits are re-thrown with the aim 0.1° and 0.25° off in 8
   directions, which gives a robustness value (since 2026-12-17: 0.06°, 0.12° and 0.25°). This runs on worker threads at below-normal
   priority. Throws that can no longer reach the target stop early: every contact keeps at most 45%
   of the speed, so the rest of a flight covers at most 1.82× the ballistic range of the current
   speed (`FastSim.AbortTarget`). The 60 anchored spots of the mirage test area take about 45 s
   (760 k throws) with the game running on the same PC.
4. **Engine confirmation.** The best `ConfirmCandidates` (at most 3 per spot, one per reference)
   are thrown in the engine. The survivors are measured as in §6 (the rings are walked in FastSim
   and only the measured edge is thrown in the engine, stepping back until it agrees: about 16
   engine throws per lineup instead of 120), then ranked with the ease score (§9).
5. **Fallback.** If no referenced lineup survives, the direct-arc search below runs (pixel aim).

**FastSim rules**, measured against engine trajectories from the dev replay server
(`-uf_replay`):
- The engine moves a grenade **twice per tick** (1/128 s each). Each step: the velocity takes the full gravity step
  (320 u/s²), the move uses the average, and after a bounce the rest of the step continues with the new velocity.
- The grenade collides as a ±2 u box, swept exactly against faces, edges and corners (`Bvh.SweepBox`). Corner rays
  only, used until 2026-12-17, missed box edges that meet mesh edges, such as the top of a door.
- A bounce reflects the velocity and scales it by 0.45.
- On floors, an impact faster than 690 u/s also loses ×(1.5 − sin angle), never above 1.
- It stops after a floor bounce slower than 20 u/s.
- Early stop (search only): a throw is dropped once it can't come within the margin of the target any
  more, later bounces included. Measured: 0 of 1877 throws that end at the target's height are lost.

Result, 98 real smokes thrown again by the engine from the same start (`-uf_replay`, 2026-12-17): median landing error
0.05 u (4.7 u on Dust2 and 2.3 u on Mirage before), 97 of 98 within 3 u. What is left is decided by a hair at an edge;
the variations of the readout and the robustness check cover that. `tests/UtilityFinder.Checks/engine-landings.txt` keeps
26 of them as a check. In the search, the engine confirmed 60 of 60 candidates.

**Standing height** (`SpotFinder.StandZ`, 2026-12-17): a player's box (32 u wide) rests on the highest ground under it, not
on the ground under its middle. On the slope at Dust2's long doors that is 1.1 u, on the tires 0.9 u and at (440, −724)
6.4 u higher. Until then every lineup found there was thrown from too low. Agrees with all recorded throws.

**The camera is lower on uneven ground** (`Sim/Camera.cs`, 2026-12-17). The game lowers a standing player's eye (the pawn's
view offset) where their box rests higher than the ground around it: 4.4 u on the slope by Dust2's T ramp fence, 11 u at the
edge of a 16 u step. Measured with a bot on 126 places (`-uf_stand <file.json>`, `Dev/StandRun.cs`): the ground is split
into squares of 8 x 8 u fixed to the map, each counts with its highest point and the area the box covers of it, and the eye
goes down by the average (93% of places within 0.03 u). The same crouched, whichever way the player looks. A jumpthrow
starts from the full eye height (the offset is gone in the air), a throw from the ground from the lowered eye. Aim points,
green areas, the readout and the crouch check all use the lowered eye. Before that the ring sat up to 1.6 degrees above the
right aim there. Results from before are corrected when the map loads (`Ui.FixAims`): same angles, new marked point.

**The full-screen crosshair** (2026-12-17). CS2 shows one while a grenade is held with the pin out; its ticks are 10 degrees
apart (measured on a screenshot: 1x = 10 degrees). When nothing clear lies at the aim itself, `DetailFinder.AlongLine`
looks for corners on its horizontal line (45 degrees to both sides) and its vertical line (32 down to 30 up):
- a corner on each line fixes the aim (`RefScreen.CrossAim`), or an edge at the aim fixes one direction and a corner on
  one line the other; the aim is then moved to go exactly through them and thrown again;
- only corners with long edges, a clear change of colour and a clear angle count (`OutlineCorners(plain: true)`); many
  alike close together (a wire fence) count less. Without this it once chose a kink under a ledge that can't be seen;
- the ticks count too (`DetailFinder.AtTicks`, 1x to 3x and 1y to 3y both ways): a corner at a tick fixes the aim alone, an
  edge across the line at a tick fixes one direction (the roof ledge at 1y says how high). `Search/BigCrosshair.cs` has the
  geometry and solves for the aim that meets two such conditions exactly;
- one corner at a tick is one place to watch, so it scores higher than two marks;
- corners against the sky (roof antennas, beams) count for more, they are the easiest to see. Textures are loaded 2000 u around
  the throw areas for them;
- aims into the open sky (`AimRef.Sky`) are kept only when they get such a mark, otherwise dropped;
- throws on the run use the marks too (2026-12-18). A long throw points 45 to 60 degrees up, where the middle of the crosshair
  crosses nothing on the way, and a running throw was only kept with such a crossing: the user's search on Cache, T start to B,
  threw 9 million grenades and kept none, then fell back to direct arcs without an aim. Now a *mark* may be what crosses the edge
  (`RefScreen.TickCues`, `Cue.Tick`, `LineupResult.ReleaseMark`: "jumpthrow when the -2y mark is at the line"). After several
  bounces the landing can't be solved for, so `AtMarks` looks at every aim within 1 degree of a throw that lands: the plane
  through the edge and the mark's direction says how far to run for that aim, and that throw is simulated. When the aim then
  moves onto a mark, any edge crossed within 40 u of the old run-up may become the one to throw at;
- **the whole horizontal line reaching a corner** (2026-12-22, `RefScreen.LevelCues`, `Cue.OnLevel`, `ReleaseMark` = "horizontal line")
  is a throw line too. On a run straight ahead, points move up or down to that line, so any corner in sight of the spot up to 32
  degrees out will do. Used are corners that stand out in the picture and joints in an outline (two panels of a metal sheet,
  `AtOutline`). The orange line drawn there is the crosshair's own, as it lies at that moment. It counts 6 points more than a tick
  when both land (`Eased`): the player watches a line, not one tick 30 degrees out;
- **a throw line must be seen coming** (2026-12-22, `InTime`): on the screen and in sight for the last 80 u of the run (40 u when the
  middle of the crosshair crosses it). Until then only the moment itself was checked. The user's Cache result #1 (looking 79 degrees
  up) was timed with a 12 u piece of a sheet's edge for the 3x tick: below the screen until about 0.25 s before the throw. The drawn
  line faces the middle of the run and is as thick as that distance needs;
- throws found only by the direct arcs go through the same once more (`Searcher`, between steps 3 and 4) and stay without an aim only
  when there is nothing to line up with;
- `LineupResult.LevelMark` / `UprightMark` / `TickMarks` hold them; they are drawn as small rings, `TickNames` ("1y") is
  shown in the hint.

While the pin is out (`PlayerUi.BigCrosshair`) the hint box isn't sent, the readout moves to the right of the vertical line
and that player doesn't get the signs in the world (`Draw.SignsAway`).

**Looking straight down ends at 89 degrees**, so the crosshair is 1.1 u ahead of the feet (0.8 u crouched). The floor ring and the
green area are drawn there, for the way the player faces on the spot.

**Jumpthrows vary with the server's uptime.** The server's clock is a float, and a jumpthrow takes the player's state at a
moment on it: the longer the map runs, the coarser the clock (0.24 ms after 35 minutes, 0.98 ms after 2 1/4 hours;
`ThrowModel.ClockStep`). Recorded: 0.01 u/s in the first minutes, up to 0.4 u/s after an hour, up to 1.4 u/s after four.
The same throw from the same spot then lands one time and misses the next. The readout uses the clock as it is, the
search's robustness check that of a map running for one to two hours. From 68 minutes on the menu offers *Reload the map*
(same map, setups and results stay), and the player is told once in chat.

**Corners.** A corner needs the box to touch a wall square to it and to be stopped sideways (a slanted wall will do).
Places that only touch a slanted wall are none: a player slides along it. The walls hold the player exactly, so only the
aim counts for a corner's precision, and its best lineups are always among those the engine confirms and measures
(`Searcher.CornersFirst`). For narrow targets the aim is moved to the middle of the landing window before a detail is
chosen (`RefScreen.Middle`).

**Direct-arc search (fallback)**

**Inputs**
- Target: point, radius and nade type.
- One or more throw-area polygons.

**Candidates**
- **Positions:** a grid inside each polygon, every 8–16 units, kept only where the
  player hull fits standing on the floor. Points flush against walls and corners
  are added too, because those are the easiest spots to find again (§6).
- **Techniques:** the 4 complexity tiers × 3 click strengths (§7).
- **Without a jump** (since 2026-12-27): crouched (eye 46 u), walking and running throws, each with its own switch in the
  settings. The grenade is made 7 ticks after the button is let go, and on the ground the player keeps moving (and
  speeding up) until then; `ThrowModel.Release` gives the speed and place. A jump freezes both at the jump instead.
  Checked against the formula and by real grenades launched from those states; the 7 ticks come from jumpthrow recordings.
- **Running and walking throws:** these need a run-up. The candidate stores a
  start point and a run direction (W along the aim yaw first). The release point
  is where the player reaches the steady speed, 245 u/s with a nade out, or
  shift-walk speed.

**Coarse pass**
- **Yaw:** within ±30° of the direction to the target, in 1° steps.
- **Pitch:** −89° to +60°, in 1° steps.
- **Execution:** projectiles are spawned in batches so many fly at once.
  `host_timescale` speeds this up, only while grenades are in the air
  (`Searcher.Thrown`). The aim-reference search before it is pure calculation
  (about 60 of 70 s), so the server keeps its normal speed there.
- **What's recorded per projectile:** trajectory, detonation point, detonation
  time.

**Simulator cleanup** Grenades in flight can't hit each other, so a whole batch
can fly at once. **Once detonated** they do interact:
- smoke puts out a molly;
- a molly can't burn into smoke;
- an HE or a bullet briefly clears smoke.

So each result must not affect the next one:
- **Before a search:** all live utility on the map is removed. That includes test
  nades from `!uf test`.
- **On each detonate event:** the plugin records the position and time, then
  removes the projectile and the effect it spawned (smoke volume, inferno, …)
  in the same tick, before it can affect another candidate.
- **Mollies:** the hit is the burst point (`inferno_startburn` or projectile
  removal on ground contact). Fires of the search are deleted, except those of
  the fire check (see "HE and molotovs" below): they burn until they have
  spread, hidden from players (`CheckTransmit`) and harmless (their damage timer
  is pushed back every tick), then they are deleted too. Fires that burn at the
  same moment don't change each other: three copies of one throw lit together
  spread exactly like that throw alone.
- **Smokes:** in-flight physics doesn't depend on other smokes, so batches stay
  valid as long as each smoke volume is removed right after it detonates.

**Refine pass** Around every hit and near miss, search on a finer grid (0.1° →
0.02°) to find the centre of the hit region.

**HE and molotovs** (measured on a de_nuke test server with bots, 2026-12-21, `-uf_fire <job.json>`, `Dev/FireRun.cs`):
- *Made by the game's factories.* `CHEGrenadeProjectile::Create` and `CMolotovProjectile::Create` (found in server.dll
  by their strings; signatures in `Sim/NativeGrenades.cs`) take position, angles, velocity, spin, the thrower's pawn and
  the item number (HE 44, molotov 46, incendiary 48). Made any other way they never go off.
- *When they go off.* An HE 105 ticks after it was made (fuse 1.5 s, but it checks only every 0.2 s), a molotov in the
  air after 129 ticks; both in their think, before that tick's move, so where they were a tick earlier. FastSim does the
  same: 104 throws on Dust2 and Mirage land within 1 u and the same tick (`tests/UtilityFinder.Checks/engine-nades.txt`).
- *HE damage.* About 98·exp(−d²/(2·117²)) without armor, d from the explosion to the chest (feet + 62 u): an
  explosion 40 u above the ground took 95 83 81 68 56 45 34 25 17 from players 24..216 u away. With armor about 0.6 of
  it in health. 80/60/40/20 HP at 74/116/156/208 u. The menu draws these as spheres around the target and the shown
  lineup's explosion; results tell the health a player at the middle of the target loses.
- *HE behind cover.* The game looks at five points of a standing player and gives a share of that damage for each the
  explosion sees: feet (4 u up) 0.2, 64 u up 0.4, 72 u up 0.2, and 8 u to either side of that 0.1 each (`Blast.Seen`,
  traced on the grenade map from 4 u above the grenade). So a ledge that hides only the feet takes a fifth; one up to
  the head takes nearly all. Fitted to 1480 players round 180 real HEs on Dust2 and Mirage, many partly behind ledges
  and walls (`tests/UtilityFinder.Checks/he-cover.txt`): 2.6 HP off on average (open formula alone: 11.3); 20 times
  10+ HP too much; where the rule sees none of the five points, 265 of 276 lost under a third of the open damage (the
  rest: thin walls 2-4 u thick that the game lets the blast through, though many thin surfaces do stop it).
  Results give the damage with cover, and what 9 of 10 throws do at least (each throw's small differences, in
  FastSim), and say how much cover shields; HE lineups are ranked by that in steps of 10 HP. The spheres stay (open
  ground); lines on the ground in the same colours show where a standing player really takes 80/60/40/20 HP. Crouching
  players are not measured.
- *Who a fire burns.* A player whose body box (32 u wide) comes within 58 u (molotov) or 49 u (incendiary) of a
  flame's middle, feet at most 48 u above it (64 u: nothing). Of 186 players by real fires the rule never says "burns"
  for one that stayed unhurt; it leaves out 4 that burned, within 1 u of its edge. Burning players lost 96 HP
  (molotov, 7 s) or 40 (incendiary, 5.5 s) in all.
- *Walls.* A wall between flame and player mostly keeps them from burning: of 102 players clear of the wall behind
  15-39 u Dust2 walls, the rule without walls burned 35 the game left unhurt. So `Fire.Burns` also asks for a clear line
  from 16 u above the flame to 16 u above the player's feet (the grenade map, `Bvh.LineOfSight`). With it none is
  wrongly burned; 12 that did burn are left out, at walls (by (45 2302), (674 777), (1135 2459)) the game let the fire
  through. Safe side: a spot said to burn does.
- *Tight spaces.* A corridor keeps the flames together: in Dust2 corridors 114-128 u wide players up to about 180 u
  (molotov) / 140 u (incendiary) along it burned in every fire, both ways, slow throw or fast; in the open behind a fast
  throw it was 3-33 %. At walls a fire grows slower: a molotov's paused up to 3 s and grew for 4.8 s, an incendiary's
  1.7 s (the search waits 5 s / 2 s for it).
- *Which way the fire goes.* The guess (`TargetShape.LandingFor`) lights each place with a fire dropped straight down and, when
  the throw places are known, with one that still flies at 600 u/s from there; the better of the two counts. Dropped only, the
  user's two over the roof on Cache burned the target in 34 % and were let in by luck (16 tries); at their real speed 64 %.
- *A molotov that bursts in the air* (2 s after the throw) still lights what is straight below, up to 128 u down (`Fire.Start`; 30
  real ones on Cache, 2026-12-22: 126 u up burned, falling straight or at 500 u/s; from 130 u up there was never a fire).
  `FastSim.FireStart` therefore reports where the fire starts, not where it bursts.
  `Simulator.Burn` looks for a throw's fire there as well (within 64 u of the burst it found none for 13 of 14 lineups).
- *Flames fall over edges*, up to about 190 u (28 edges: 187 u yes, from 192 u on none). So a molotov on a roof or a box burns
  who stands below. The user's of 2026-12-22 on Cache did; the search, which only took bursts at most 40 u over the target's floor,
  threw 9.9 million and kept none. `TargetShape.LandingFor` now lights its guessed fires on every surface around the spots
  (`FireGuess.Levels`: ground, box, roof), and the search aims at the surest of all. When these are just out of range, a throw
  that lands on the way there counts too (`SolveAim`, `passed`).
- *FastFire* (`Sim/FastFire.cs`) spreads a fire in the map's walls without the game, to guess where to land: up to 16
  flames, each 45-75 u (incendiary 28-55 u) from a parent, at least 0.95 of the shortest step from the others, within
  150 u (110 u) of the first; parents are one of the 3 newest 30 % of the time, else any; directions away from the
  start (fast throws: along the throw); a wall stops a step short of it, and a step that hits one sooner than the
  shortest step is tried again. Against 640 real fires (open Nuke, Dust2 walls and corridors) its burn chances are 4.5 %
  off on average, at worst 25 % too low.
- *How far a fire spreads.* Molotov (T): 16 flames at most, after up to about 1.9 s, up to about 200 u from the burst.
  Incendiary (CT): 16 flames after about 0.4 s, up to about 160 u. Fast throws spread forward and hardly back. Within
  60 u of the burst all 200 fires burned in every direction.
- *Why the chance must be measured.* A fire is the same every time for the same throw (12 of 12), whatever the entity
  number or the time; a throw 1 u/s faster spreads quite differently. So a lineup's chance comes from lighting the same
  throw with the small differences of aim, spot and timing a player has (`ThrowCheck.Launches`: 25 throws, 37 for
  run-ups).
- *The molotov target.* The user marks where players stand who must burn: a spot, a line or an area
  (`TargetShape.ForFire`: spots 40 u apart over it). Before the search, FastFire lights 16 fires every 16 u around
  the spots, thrown straight down (`TargetShape.LandingFor`, about 0.2 s, kept per map and spots): a landing counts
  where 50 % of them burn every spot (or 0.6 of the best place, when nowhere reaches 87.5 %; a fast throw's fire does better
  than one thrown straight down, and those over 70 % are lit for real first), and the search aims at the
  surest places nearest the middle. In a corridor that reaches far along it (Catwalk, spots 140 u apart: landings up to
  120 u from the middle, 10 of 16 lineups then 25/25 with real fires); without the map's walls, landing within 64 u of
  every spot counts. The yellow line on the ground shows that region. Then the best 16 lineups (`FireCheckLineups`) are lit for real
  (`Simulator.RunFire`) and ranked by the share of fires that set every spot on fire, in steps of a tenth. A shown
  molotov lineup draws on the ground where nine of ten of its fires burn (red) and where half do (yellow), and each spot
  green when nine of ten fires reached it. T throws a molotov, CT an incendiary.

**Hit test** For every nade type: the detonation point is within the target
radius of the user's target point.
- **Mollies:** the burst position, close enough to every spot to burn (see
  "HE and molotovs" below).
- **Smokes:** there is no separate sightline check. You choose the smoke point
  yourself and check its coverage with `!uf test`, so landing on that point is
  what counts.
- **Smoke radius:** the default is small (about 24 units), since a smoke that's
  half a body off can open a gap.

### Side-steps from a corner, and spawns (`RefScreen.StepAside`, setting `SideSteps`)

The user's smoke of 2026-12-18, 11:58 (T start to B doors): line up in the corner by the car, walk left with the mouse still until the
crosshair reaches a line, run, release at the roof's edge. It was missed because moving throws only ever began in a corner, at a
wall or on the free grid; its run begins on open ground, 167 u from the corner.

- From each corner and spawn (24 at most): first the throws that land from places beside it are collected, with run-ups of 40 and
  75 u. Aims around those (pitch ±4°) are then tried from the corner. Every edge the crosshair meets on a step of 8 to
  260 u to either side is a place to stop, every edge on the run after it a place to release, and each pair is thrown.
- The way must be walkable, and the throw must still land when the stop is 1 or 2 u off (`Robustness`).
- A step costs 15 points of complexity; its spot counts 75 at most. About 5 s more per search.
- In the game: line 1 (stop, pink) and line 2 (release, orange) are the map's own edges at the crossing (`EdgeTrace`: the mesh edge nearest to
  it that the crosshair really crosses, as far as it is in sight, 4° either way; for things that are only drawn, like an air conditioner, what is
  seen around the crosshair). Until 2026-12-18 the line joined the two farthest changes on a circle around the crosshair, which at a roof's
  corner lie on different houses. Results from before get their lines when first drawn. The tags "1: STOP" and "2: THROW" stand
  beside the crosshair, on opposite sides, 1.6° high (`Ground.Beside`). `fastsim cues <session.json> <map>` lists lines and tags,
  `fastsim cuestat <map>` tests random crossings all over a map (2026-12-18, ten maps, 28,900 of them: 1.3% without a line, 2% more than
  0.35° off, 1.2% on no edge).
- **Edges the crosshair slides along are no cue** (`RefScreen.NoLine`, within 41° of its way; judged by the line that gets drawn, and a crossing without any line is none either. Old saved results lose such a line when loaded, `LineupResult.DropSlidAlong`, and show a cross and "⚠ no line"): a hair to the side they come much earlier or
  never, and their line runs away from the player (the side of a roof, 2026-12-18).
- **The moment of the jump** (`JumpRoom`): how many units early or late a moving throw may be let go and still land, in milliseconds of
  running. Until 2026-12-18 only aim and place were varied. While speeding up every tick changes the distance: one lineup had 5 ms, one to
  release after 2.1 u had none, and three throws of it landed 249, 473 and 1190 u off. At full speed the landing only moves along with the
  player: 60 to 130 ms are common. It counts in the screening (`Robustness`, easy from 60 ms) and in the precision (the lowest of
  aim, place and jump; 10 ms = 0, 120 ms = 100). Below 10 ms only luck hits it: left out, unless there is nothing else (then the best three,
  marked "⚠ luck"). `fastsim room <session.json> <map>` lists it. The live readout judges aim and place only and says so
  ("if you jump ON THE LINE").
- **Beams have no colour on a bright wall:** the game adds them to what is behind, so there everything becomes white (the pink stop line at the white
  house was there and could not be seen). Texts keep theirs. These lines and the bars on the floor are therefore texts: rows of full
  blocks, with a wider black row behind (`Draw.Bar`). Rings, areas and flight paths are still beams. In the corner the readout judges the throw
  as it would be after the step.
- **Spawns:** a player cannot choose where to begin, so every lineup starts on the spawn: standing throws, runs from it
  (run-ups of 10 to 200 u, let go where the crosshair crosses an edge), side-steps. Before, the fallback put the
  *release* on the spawn and the run behind it.
- Looking into it: `fastsim setup <session.json> <map> corners|spawns` (`UF_NEAR="x y z pitch yaw"`: the results closest to that throw),
  `fastsim step`, `fastsim landmap` (how many aims land per step and run-up).

### Only spots players get to

A throw area can include roofs, wall tops and places behind clips. `Search/Reach.cs` starts from the nav
areas connected to the spawns and moves the player box over the player collision (clips included): walking
with 18 u steps, crouch-jumps up to 65 u, running jumps off edges, drops. Spots that can't be reached are left
out, and floors below a roof are searched too. Checked on Dust2: the metal roof in front of long is out, and
all 128 different places the user has thrown from on two maps are in. It takes 0.4 to 1.3 s per search.
Boosts by a teammate and ladders without nav connections are not covered.

Spots at walls are where the player really stops (`SpotFinder.Touch`): the first contact of the player box,
minus the 1/32 u the game keeps from every surface. Rounding them to half units put a spot 0.28 u inside a
fence, out of reach, and measured the lineup from a place nobody can stand. Checked against recorded
positions at two walls: equal to 0.01 u. The green floor outline ends at the wall too.

---

## 6. Precision score (deterministic)

For every hit we measure **how much error it tolerates**. Each dimension is
perturbed while the others are held at the nominal values.

**Aim tolerance (degrees)**
- Perturb yaw and pitch around the nominal values, with an adaptive step down to
  0.01°.
- `aim_tol` is the radius of the largest circle around the nominal aim in which
  every throw still hits (the inscribed radius of the hit region).
- It is also reported in screen pixels at 1920×1080 16:9 (about 12.6 px per
  degree), so you can see it as "you have ±N pixels".

**Position tolerance (units)**
- Offset the standing spot in 8 directions along the floor, up to 16 units, in
  0.5-unit steps.
- `pos_tol` is the smallest offset in any direction that makes the throw miss.
- **Wall/corner anchoring:** if the player hull is touching a wall on one side, the
  player can press into it, so error is only possible away from the wall:
  - Directions into a touched wall are dropped from the minimum.
  - In a corner, two axes are fixed, so the position is effectively exact.

  This is the deterministic replacement for "how reliable is this spot".

**Run-up tolerance (running/walking throws only)**
- Error in the run-up start point along the run direction.
- Release speed is treated as constant, because jumpthrow binds release at a fixed
  point.

**Combining** Each tolerance maps onto 0–100 on a log scale between a
"pixel-perfect" floor and a "forgiving" ceiling. Both are configurable:

| Dimension | 0 at | 100 at |
|---|---|---|
| Aim | ≤ 0.05° | ≥ 1.0° |
| Position | ≤ 1 unit | ≥ 16 units (or anchored) |

`precision = min(aim_score, pos_score)`. The weakest link decides, and the result
says which one it is: "aim critical, position forgiving".

---

## 7. Complexity tiers

As you specified, simplest first:

| Tier | Technique | Variants |
|---|---|---|
| 1 | Standing throw | L, R, L+R |
| 2 | Standing jumpthrow | L, R, L+R |
| 3 | Running jumpthrow | (L, R, L+R) |
| 4 | Walking jumpthrow | (L, R, L+R) |
| 5 | Crouched jumpthrow (crouched from aiming to release) | L, R, L+R |

`complexity = tier` (1–4), mapped to 100 / 70 / 40 / 20 by default; crouched jumpthrows get 60.

---

## 8. Timing (round start)

Time 0 is the end of freeze time. Times are those of the way a player really runs (`RunPath`, see 8a) at 250 u/s with the knife
(configurable). The nav mesh only says which areas are near: per spawn, the ways to the three nearest are worked out. Until
2026-12-18 the distances were those over the middles of the areas, 30 to 37% too long. A way takes 0.2 to 0.5 s to work out, so
all this runs beside the search, on half the cores.

CT and T spawns are randomised, so every time is given as **best / worst** over all
spawn points of that side that a Premier match uses.

**Which spawns those are** (`Model/MatchSpawns.cs`): the maps say so themselves. Every `info_player_*` has `enabled` and
`priority`, and the game fills the lowest number first. Premier and Competitive are the same game mode on the same map
files, nothing in the maps tells them apart, so they use the same spawns. Enabled with priority 0 (read with `MapTool spawns <map.vpk>`,
2026-12-18), T/CT: Dust2 15/5, Mirage 10/5, Inferno 5/6, Nuke 8/5, Overpass 11/5, Anubis 11/5, Ancient 5/5, Train 6/8,
Vertigo 5/5, Cache 10/5. Read live from the running map, so workshop maps and updates work too. With fewer than five, the next number
is added. They are named west to east ("T4") and marked with a ring for both sides, T gold, CT blue, chosen ones green (setting `SpawnMarkers`).
A round restart removes every beam and text from the world, so all that is up is drawn again after each one
(`Ui.RedrawLost`). Outside the steps that use a ping, pinging a marker puts the player on that spawn. In the throw
area step a ping within 24 u of one chooses it (again: takes it out) instead of drawing a corner; "Spawns" folds out
Choose by ping, All, None. A setup can have spawns, areas or both (`SearchSetup.HasPlaces`).

**Thrower timeline** (for side T; CT works the same way)
```
t_deploy = travel(spawn → lineup start)
         + setup        (time to line up; default 1.0 s for an anchored spot, 1.5 s otherwise)
         + side-step, run-up (the lineup's own distances, at the speed with the grenade in hand)
         + flight       (simulated: release → detonate event)
         + bloom        (smoke only: measured delay until the volume is opaque)
```

For a lineup on a spawn, travel and setup are 0: it is lined up in freeze time.

**Opponent reference times** These are computed with LOS raycasts against the
collision triangles, plus the nav pathing above.
- `t_LOS_open` (smoke): based only on the smoke's detonation point. It's the
  earliest moment on the thrower's team's way to the nearest such nav areas at which the smoke
  point is in sight (the point itself or a head there; `Timing.Sees`). That's when they step into the line the smoke is meant to cover. The
  defenders' earliest LOS to the smoke point is shown too, for information, since
  CTs can hold the angle early.
- `t_enemy_arrive`:
  - **HE and molly:** the earliest time an enemy reaches a nav area within the
    target radius of the detonation point.
  - **Flash:** the earliest time an enemy reaches any of the marked viewpoints
    (§3a). Those are the spots the flash is made for.

**Pass/fail and margin**

| Nade | Requirement | Margin |
|---|---|---|
| Smoke | `t_deploy ≤ t_LOS_open` | `t_LOS_open − t_deploy` |
| Flash, HE, molly | `t_enemy_arrive − window ≤ t_detonate ≤ t_enemy_arrive + slack` | Distance from the ideal "slightly before" point. Defaults: window 1.5 s, slack 0.3 s |

What the HUD shows for a selected lineup:
```
T  spawn→lineup 7.8–9.1s | setup 1.0s | flight 2.3s | bloom 0.6s | deployed 11.7–13.0s
T first LOS to smoke point 12.9–14.1s → margin −0.1 … +2.4s (worst case misses)
CT first LOS to smoke point 13.5–15.4s
```

### 8a. Rush test (`UI/Ui.Rush.cs`, `Model/RushTest.cs`)

"Is it in time?", played instead of calculated. Under a result, More about it > Rush test: choose the thrower's spawn and one's
own (menu or ping) and start. The player stands on their spawn; when they start to run, the clock starts and a
simulated thrower runs to the lineup with the knife, lines up, and throws a real grenade. R starts it again.

**What counts for a smoke is the first look:** the moment the runner first has the smoke's point in sight (checked every tick
from their own eye, `Timing.Sees`). The smoke has to be up by then, the second it takes to spread included. The hint box shows that
moment as it happens, and the verdict at the end ("In sight at 12.3 s, smoke up at 10.0 s: in time by 2.3 s"). HE, molotov
and flash are still judged by when the runner is there.

**Kept tests:** every finished test is saved with its lineup (`LineupResult.RushRuns`, the last 12) and listed under "Past tests" on the
rush test page. Selecting one sets the same two spawns again. The result's own page shows the last verdict.

- *The run* (`Search/RunPath.cs`): the nav route, pulled tight with the player box, at 250 u/s. Routes over the centres of nav
  areas are 30 to 37% too long (T4 to the tall crate: 2248 u against 1620 u; a separate grid
  search finds 1695 u).
- *Lining up* (`Sim/LineupClock.cs`): from walking to within 40 u of the spot until the release, at most 20 s; not after a teleport,
  the menu, noclip, or a second throw without leaving. A result uses the median of the last ten throws, one's own first,
  and without any the default. "Measure it: walk to the spot" is for practising it.
- *The grenade*: smokes and flashes go off by themselves. HE and molotovs are made by the game's own factories
  (`Sim/NativeGrenades.cs`) and go off by themselves too; made as plain entities they flew on and never went off.
- *Test without a player:* `-uf_rush <session.json>` on a dev server, with a bot; `UF_NADE` picks another grenade.

---

## 9. Ranking

1. **Timing.** Nothing is dropped for timing: late throws get a timing score of 0 and are
   flagged ⚠. Until 2026-12-14 they were dropped, which silently hid every hit when the smoke
   reference (own team first sees the target) was a few seconds into the round.
2. **Score.** `score = w_t·timing + w_p·precision + w_c·complexity + w_e·ease`, with default
   weights 0.4 / 0.4 / 0.2 / 0.4, editable in `config.json`.
   - Ease = 60% aim reference score + 40% spot:
     - reference: sky corner about 90–100, intersection about 25–70, none 0;
     - spot: corner 100, wall with an edge underfoot 65-100, wall end 80, bare wall 25, free 0.
   - A lineup with no room for error (precision 0) gets 40% of its score, or 70% when the smallest step
     of both tests (0.05° of aim, 1 u of position) still lands.
   - The timing score saturates: a margin of 1.5 s or more counts as a perfect 100.
3. **Deduplicate.** Collapse near-identical lineups, keeping the best of each
   cluster.

Each result row shows: rank, technique, the three sub-scores, the critical input,
the deploy time vs the opponent time, and the setpos/setang.

---

## 10. Valve-style guides (annotations)

CS2 has a built-in annotation system for grenade lineups: a position marker, an aim
marker, the landing spot and title/description text. Files are saved per map under
`csgo/annotations/local/` and loaded in game.

`Guide` writes what the plugin shows at a lineup, out of what the game's guides can draw:
- "main" node: the spot. Seen from afar: name, throw, where to stand; both fade when the player is there.
- "aim_target" node: 100 u in front of the eye, not on the wall. The marker has a fixed size that is meant for that distance (the
  game's own guides have it there). Its text is the steps of the plugin's sign, one a line, above the crosshair or beside it where a roof
  or wall is in the way, nearer and smaller in tight places.
- "destination" node: where it lands.
- text nodes: a small open cross on the exact aim point on the wall, the way on the floor, "STOP here", "JUMPTHROW here", and the
  lines "1: STOP" and "2: THROW", in the plugin's colours. Lines are texts of full blocks, as in `Draw.Bar`.

How the game treats a text (client.dll, 2026-12-18): it stands at Position + TextPositionOffset turned by Angles, but fades by the
distance from Position (aim nodes: from their main node). So every text has the spot as its Position, and lines only show at their own
lineup. Text nodes don't care what is in the hand, only grenade nodes do; but hiding a node hides all that name it as `MasterNodeId`. So the
texts name the aim node (not the main node: that one also hides within 50 u of another lineup's spot, in the middle of a run). Desc hangs
down from its point, Title stands on it. A letter is 0.05 u per FontSize. TextAngleOverride (x, y, z) becomes the angles
(180 - z, y + 90, -x - 90). `\n` breaks lines. 300 nodes at most, 30 in a match: the grenade nodes come first in the file, and lines are left
out when there is no room (`Guide.MaxNodes`).

Guides are loaded by the **game client** (`c_cs_map_annotations.cpp` is in client.dll), from its own
`csgo/annotations/local/<name>/<name>.txt`; a dedicated server's copy is never read. So `GameFolder` finds the CS2 that is
played (the running game, else Steam's library list; never one with plugins) and "Save to guides" copies the file there.
No command takes a file. `annotation_load <map>` (read from client.dll, 2026-12-18) looks the **map** name up in `WorkshopAnnotationMgr`, which
holds the guide picked for each map in the Play menu (Practice, Enable Map Guides, "Local Storage: uf_<map>"); with none picked the path
is empty: "Error loading file  : Missing file ''". The menu's list is made once per start of the game from
`annotations/local/*/*.txt` by their `MapName`, so a new file needs a restart, a rewritten one only `annotation_load <map>`. A picked
guide also loads at every round start, on any server that allows guides. The old `sv_allow_annotations` is gone (2026-12-18):
`sv_allow_annotations_access_level` is 0 to 2, 2 allows creating too; the server sets 2.

**The lineup the player is on** (`LineupMatch.Pick`): its lines are the ones drawn. The one begun stays through side-step, run and throw;
another takes over only for who stands still at its start. Before, the nearest one did: the run of one lineup passes the start of the next
(Dust 2 T spawn), and the lines seemed to move along the walls.

**Pings:** the game gives 5 pings, each back after `player_ping_token_cooldown`. That setting needs cheats, and the server turns
cheats off once it is empty, which puts it back to 20 s (and infinite ammo off): after a reconnect pings ran out. `EnsureCheats` now sets all practice settings
again, and the five times (`PingTokens`) are cleared after every ping. About 0.3 s between two pings is fixed in the game
(`-uf_ping` lets a bot try).

To verify first: the exact node keys and the console commands
(`annotation_create` / `annotation_save` / `annotation_reload`).
Plan: create one annotation by hand in-game, save it, and copy that file's format.

---

## 10a. Anti-cheat / safety setup

- **Everything runs server-side.** The plugin, the menus, the text panels and the
  beams are made of normal game entities that the server creates. The game
  client stays unmodified: nothing is injected and no game files are changed on
  it.
- **Use a separate dedicated server install.** Install it with SteamCMD
  (`cs2` dedicated server, app 730) in its own folder, and put Metamod and
  CounterStrikeSharp **only there**. Then join it from the normal client with
  `connect localhost`.
- **Never install Metamod into your game client's folder.** That means not
  editing the client's `gameinfo.gi` and not hosting from the in-game "Practice"
  listen server with plugins. That is the one setup that loads third-party code
  into the game client itself.
- **No server login token is needed** for a LAN/local server (`sv_lan 1`).
- **Stay out of skin, glove and agent changers.** Valve's server guidelines
  target those. UtilityFinder doesn't touch items.

## 10b. Using results on servers started from the game

A "server started from the game" means `map de_mirage` in the console or a
practice lobby with friends. These are listen servers inside the game client, so
the plugin can't run there safely (§10a).

| Option | Works on official maps | Safe | Notes |
|---|---|---|---|
| **A. Search on the dedicated server, use the guides anywhere** | ✓ | ✓ | **Chosen.** The search and the interactive UI run on the dedicated server. The exported annotation files are plain data that the game's own guide feature reads, so they show in a `map de_mirage` session or a friends lobby. No plugin is needed there |
| B. Metamod/CounterStrikeSharp inside the client (`-insecure`) | ✓ | ⚠ | Needs an edited `gameinfo.gi` and `-insecure`. VAC is off for that session and you must undo the changes before playing matchmaking. CounterStrikeSharp doesn't officially support listen servers. **Not recommended** |
| C. Valve's `cs_script` in a workshop practice map | Only on that map | ✓ | Fully official and works in friends lobbies. But the script lives inside a map, and official maps can't be edited. Whether the API can spawn grenades with an exact velocity is unknown. Possible later project |

Option A is supported by the export: `!uf save` writes into
`csgo/annotations/local/<map>.txt`, or into a folder you can copy from.

To verify:
- whether a lobby host's annotations show for friends, or whether each player
  needs the file;
- whether `sv_allow_annotations` / `sv_cheats` is needed in the lobby.

## 10c. One-click install and launcher

**Goal:** the user downloads one file, clicks Install, and later clicks **Play**.
There's no SteamCMD, no Metamod, no config editing and no console.

### UtilityFinder Launcher (Windows, single `.exe`)

A small C#/.NET program, the same language as the plugin, published as one
self-contained `.exe`, so no .NET install is needed. It has a simple window:

```
┌ UtilityFinder ─────────────────────────────────┐
│ Status: ✓ Ready (server up to date)        │
│ Map: [ de_mirage ▾ ]                       │
│ [ ▶ Play ]                                 │
│ ☐ Let friends on my network join           │
│ ☐ Let friends join over the internet       │
│ Install folder: D:\UtilityFinder   [Change]   │
│ [Update now]  [Open guides folder]  [Uninstall] │
└─────────────────────────────────────────────┘
```

### First install, fully automatic

1. **Pick a drive.** The launcher shows the free space and suggests the drive
   with the most room. The server needs tens of GB (see "Disk space" below).
2. **SteamCMD:** downloaded from Valve's official URL into
   `<install>\steamcmd`.
3. **CS2 dedicated server:** `steamcmd +login anonymous +app_update 730 validate`
   (no Steam account needed). A progress bar is parsed from SteamCMD's output.
4. **Metamod:Source (CS2 build):** the latest compatible version, from
   AlliedModders.
5. **CounterStrikeSharp:** the *with-runtime* release from GitHub, which includes
   .NET, so the user installs nothing.
6. **UtilityFinder plugin**, and the **map data** for the ten maps (`MapDataUpdater.cs`, since 2026-12-28; before, it came
   with the zip and got old). The launcher makes it from the server's own `maps/<map>.vpk` and `pak01`, with the exporters of
   `tools/UtilityFinder.MapTool`: 64 s for all ten, about 10 s for one. Each Play compares a hash of the package's table of
   contents (it has every file's checksum) with `<map>.source` and makes only changed maps anew. A map that can't be read
   keeps the data it had. The work runs in a second start of the launcher (`--mapdata`, two at once, up to 1 GB each).
   Raise `MapExport.Version` when an exporter changes, so everybody's data is made anew. A change only in `pak01` (shared
   textures) isn't noticed.
7. **Patch `gameinfo.gi`** in the **server** folder only, to load Metamod.
8. **Write the configs:**
   - `server.cfg` with `sv_lan 1`, `sv_cheats 1`, practice settings, no bots,
     long rounds, infinite nades and annotations enabled.
   - `utilityfinder/config.json` with the defaults.
9. **Desktop shortcut** "UtilityFinder".

Every download comes only from the official source (Valve, AlliedModders,
GitHub releases). Checksums are verified where they're published.

### Play button, every time

1. **Check for a CS2 update.** CS2 updates often, and a server on an old version
   can't be joined. If there's one, the launcher runs SteamCMD `app_update`
   first.
2. **Re-apply the `gameinfo.gi` patch,** because every CS2 update overwrites it.
3. **Check Metamod and CounterStrikeSharp versions.** After a CS2 update they
   sometimes need a new release. The launcher fetches it automatically, or, if
   none exists yet, shows: "CS2 just updated — waiting for
   CounterStrikeSharp fix. Guides still work in normal lobbies (§10b)."
4. **Start the server** hidden in the background, on the chosen map. (`+ip
   127.0.0.1` doesn't close the port to the home network, measured 2026-12-28; the router keeps
   the internet out.) Then it waits until the server responds.
5. **Launch CS2 and connect,** via `steam://connect/127.0.0.1:27015`. The game
   opens straight into the server and the UtilityFinder menu appears.
6. **Shut down.** When the game closes, the launcher stops the server.

### Errors in plain language

- Port in use: "another server is running — stop it?"
- Not enough disk space.
- Server crashed: the launcher shows the last log lines and has a "Send log"
  button that only copies the log to the clipboard.
- Windows firewall: only matters when "let friends join" is ticked. Then the
  launcher adds a rule for that port, after asking.

### Disk space

The dedicated server is a full second copy of CS2's game data.
- **Default:** a separate full install. Safe and simple.
- **Option "Share files with my CS2 install" (experimental):**
  - The server folder **links** to the big, read-only content files of the
    existing CS2 install. These are NTFS hard links, on the same drive only.
  - Only small files (`gameinfo.gi`, `addons/`, `cfg/`) are real copies in the
    server folder.
  - The client's own folder is never modified. Saves most of the space.
  - **Catch:** after every CS2 update, the launcher must rebuild the links
    before starting.
  - Off by default until it's proven reliable.

### Updates and uninstall

- The launcher updates itself and the plugin from GitHub releases. It checks on
  start and asks before updating.
- **Uninstall** deletes the install folder and the shortcut. It asks whether to
  keep the saved guides and lineups.

### Later

- **Linux:** the same steps as a shell script.
- **Optional tray mode:** the launcher keeps running in the tray to restart the
  server or change the map without closing the game.

## 11. Build order

0. **Launcher, minimal version:**
   - Automatic install (SteamCMD, server, Metamod, CounterStrikeSharp,
     `gameinfo.gi` patch, configs) and the Play button (update check →
     start server → connect).
   - Built first, so every later step is tested with the same one-click setup
     users will get.
1. **Server and skeleton:**
   - Create the plugin project and the `!uf` command framework.
   - Add beam drawing, the ping-event hook and ping modes (target / area / test),
     "throw to mark", throw-area polygons, `!uf test` and `!uf clear`.
   - Flash viewpoints, the suggested air point and its edit mode.
   - Screen-menu framework (point_worldtext and keys), the guided wizard
     shell, center hints and world labels.
2. **Throw model and simulator:**
   - Throw recording and the launch formula.
   - Spawning projectiles in batches, detonation events, trajectory logging.
   - Validate against 3–5 official lineups on Mirage.
3. **Search and precision:**
   - Coarse → refine search, the hit test, aim and position tolerance, wall
     anchoring.
   - Acceptance check: on Mirage, the search should find known lineups again.
4. **Timing:**
   - awpy export of nav, tri and spawns.
   - C# A* and BVH raycasts.
   - LOS to the detonation point (smoke) and enemy arrival times (other nades).
5. **Ranking, UI, export:** the result menu, HUD timings, the annotation exporter
   and `config.json`.

## 12. Open questions

- **Run-ups:** forward-only (W) at first. Strafe run-throws (A/D) can come later.
- **CT-side utility:** same pipeline with sides swapped. For example, a CT molly
  should land before T arrival.

---

## 13. Implementation status (v0.1, 2026-12-13)

Built:
- **Launcher.** Install, update and Play: SteamCMD, server, Metamod, CounterStrikeSharp,
  `gameinfo.gi` patch, config, start/stop, server-ready check (A2S query), connect via
  `steam://`, firewall rule, log copy, uninstall.
- **Plugin.** Everything in §3–§10:
  - ping modes, flash viewpoints with the movable point, test detonation;
  - screen menu with guided steps, explanation panel and hints;
  - background throw recording (replaces calibration) and an optional simulated-twin check;
  - engine-based simulator, search, precision, timing, ranking;
  - annotation and setpos export.
- **Self-checks.** 30 pass: raycasts, throw model, real throws reproduced, ballistic aiming,
  ranking, nav pathing, timing, annotation format. On real Mirage and Inferno data, the
  sightline checks match awpy on 400 of 400 samples.
- **Map data.** Collision comes from the game's own map files: `tools/UtilityFinder.MapTool`
  (ValveResourceFormat; a separate tool, never part of the plugin) reads `world_physics` from
  `maps/<map>.vpk` and sorts each collision layer by who hits it:
  - `<map>.tri`: thrown grenades (world, grenade clips, glass; not player clips, not the foliage
    and detail layers that exclude `csgo_thrown_grenade`, not the sky). Grenades fly through the sky layer:
    until 2026-12-16 it was in here as a ceiling (712 on Dust2) and cut off every higher arc. 80 random
    engine jumpthrows per map, median landing error before → after: Dust2 708 → 1.6 u, Mirage 521 → 0.9 u. FastSim on Mirage against 29 real
    smokes: 90th percentile 17.6 u (awpy mesh 85.5 u), 27 of 29 within 24 u (awpy 25).
  - `<map>.player.tri`: players (world, player clips; not grenade clips or sky). Spots, floors,
    run-up paths.
  - `<map>.sight.tri`: what you see (no clips, no sky). Aim references, sightlines, markers.
  - `<map>.look`: visible surfaces with their colour textures (`MapTool look`, 20–90 MB per map). Texture
    details for aims, open floor spots and release lines. Not in git: too large, rebuilt from the game files.
    **Wires** (`Ropes.cs`, `path_particle_rope_clientside`; 117 on Dust2, none drawn on Ancient and Cache) are not in
    the map's meshes: the client hangs them up when the map loads. The export repeats its steps: one point per 30 u of
    path (whole links only), gravity 255 u/s², drag 10 % per 1/30 s, and once per 0.01 s each link is pulled with
    strength 15 × 0.01 to `slack` × the average link (±1 %), so the sag grows with the square of the span. The rule is read
    from `particles.dll` (`C_OP_RopeSpringConstraint`), the single pass per step is fitted: the code says up to 3.
    Measured in a user's screenshot (`fastsim shotfit`: finds the camera by matching the picture with the drawn map,
    1,951 patches, median error under 0.1 px): 78.5 and 88.5 u over 994 and 1,074 u; computed 78.6 and 88.6.
  Nav graphs come from the map's own `.nav` too (`NavExport.cs`): same areas, middles and links as awpy's on the seven maps
  that hadn't changed since. The old awpy meshes are kept in `mapdata_awpy`.

Not done yet:
- Linux launcher.
- The disk-saving "share files with my CS2 install" option.
- Launcher self-update.

**Tested in game on 2026-12-13 (de_mirage):**
- **Launcher end to end:** install and Play. The server starts, the plugin loads and CS2 connects
  (cold start uses `steam://run/730//+connect …`, verified through an A2S player count).
- **Simulated grenades:** verified against 11 real smoke throws (standing tosses up to about
  3,000 u jumpthrows) and 2 flashes. The copy lands exactly where the real grenade did (0.0 u).
  Lessons learned:
  - `CreateEntityByName("smokegrenade_projectile")` starts with gravity, friction and
    elasticity 1/1/1. Real throws use 0.4/0.2/0.45, set by the game's own create function.
  - Writing those values (or touching the spawn sequence) before the grenade has started moving
    makes the engine delete it. So `Simulator` sets them, including `ActualGravityScale`, on the
    first tick it has moved, and corrects that tick analytically.
  - A smoke may only count as "at rest" after it has moved away from its start.
- **Menu:** works. The ping event delivers positions. Manual calibration was removed in favour of
  background throw recording (§4).

- **Test detonation (smoke):** pops on the ping spot (2026-12-13). A smoke made with
  CreateEntityByName never pops, so test smokes go through the game's own factory
  (`CSmokeGrenadeProjectile::Create`, signature from MatchZy's gamedata, `Sim/NativeGrenades.cs`).
  If a CS2 update breaks the signature, it falls back and logs a warning. Search smokes don't
  need it: the simulator detects the resting smoke itself.

- **Reference search:** end to end on a headless dev server (`-uf_search <session.json>`,
  2026-12-14), with the user's mirage T-spawn smoke. It took 46 s:
  - 400 spots, 90k references and 960k FastSim throws gave 18–30 candidates;
  - 9 were confirmed in the engine, giving 8 lineups;
  - the best two aim on geometry corners with ±0.25–0.35° of aim room and ±4 u of position room.

Still to test, in this order:
1. **Lineup search in game:** results switched on and off, thrown at the spot, then export.
2. **HE and molotov copies:** same twin check as smokes and flashes. HE damage through walls and floors.
   A thrown molotov's fire against the chance lines of its lineup.
3. **`player_ping`:** that it fires for every ping, and that its position is the marker's.
4. **Panels:** the explanation panel's angle and size (the in-world text in front of the camera)
   and the center-HTML menu at 1080p and 1440p.
5. **Movement freeze:** that it releases correctly (MoveType), and the E hold/tap detection.
6. **Annotations:** that the game loads the exported file
   (picked in the Play menu, then `annotation_load <map>`).

### Read through on 2026-12-22

Rules that came out of reading the whole plugin for mistakes:
- Rays along an axis hit surfaces exactly on a seam: the boxes of `Bvh` are 0.002 u larger than what is in them.
- A map start cancels the running search, and results never go into another map's session.
- Results that are ranked again keep every lineup (`Ranker.Rank(..., keepAll: true)`); only a search drops some.
- `MapSession.Save` writes a new file and puts it in place of the old one.
- What needs the world to itself asks `Ui.NoSearch` first (test grenades, clearing them).
- A player who dies or leaves is let go: menu, hold, a flash point on the move, a rush test.
- Molotovs: before the search chooses which lineups to measure, each confirmed one gets six real fires (`Searcher.BySureFire`, about
  5 s). On the Cache roof the best lineups went from 35 of 37 to four with 37 of 37; the offline guess can't tell them apart.
