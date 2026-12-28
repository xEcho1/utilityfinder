# UtilityFinder

Finds and ranks CS2 grenade lineups on your own local practice server.

You mark where a nade should land and where you'd throw from. UtilityFinder simulates throws with
the real game physics and ranks the ones that land by three things:
- **timing:** is it there in time for a round-start execute?
- **precision:** how exact must your position and crosshair be?
- **simplicity:** standing throw → crouched throw → jumpthrow → crouched jumpthrow → running → walking (both with or without a jump).

The design is in [DESIGN.md](DESIGN.md).

## For players

1. Unzip `UtilityFinder.zip` anywhere and run `UtilityFinder.exe`.
2. Click **Install**. It downloads the following, which together take about 60 GB:
   - SteamCMD (Valve);
   - the CS2 dedicated server (Valve, anonymous login);
   - Metamod:Source (AlliedModders);
   - CounterStrikeSharp (GitHub).

   Then it prepares the map data from the server's own map files (about a minute, once). After a CS2 update that
   changes a map, the next **Play** does this again for that map, in about 10 seconds.

   It sets everything up in its own folder. Your normal CS2 install is never touched.
3. Pick the starting map and click **▶ Play**. The server starts in the background and CS2
   opens and connects to it. The map in the launcher is only where the server starts: switch
   maps in game any time with **Hold E → Change map**, no restart needed.
4. In game:
   - The menu opens on its own. **Hold E** to open it again later.
   - In the menu: **W/S** move, **left click** select, **right click** back, **R** close.
   - **Change map** in the menu switches the server's map. Setups and results are kept per map.
   - The guided search walks you through every step. You mark spots with the **ping**
     button (middle mouse).
   - The target can be a point, a line or an area: the first ping sets a point, each further ping
     draws a line, and pinging the first point again closes it into an area. **R** takes the last
     point back, **hold E** when done.
   - In the results, **left click** shows or hides a lineup; show as many as you like. Stand at one
     and UtilityFinder follows you: above the crosshair it says whether a throw from where you stand
     and aim now lands. **Tap E** there for the full explanation, **R** for the markers
     (switched off, they come back when you leave the spot or show another lineup).
   - Setups are named after the map's own places, for example "Outside Long → Mid Doors". **Rename it** on
     the review page lets you type your own name in chat.
   - With friends on the server, one player leads: only they set the target and throw areas and search.
     That is you, until you hand it over in the menu (**Who leads**). Everyone picks their own lineups
     from the results.
5. Closing CS2 stops the server.

**Friends over the internet:** switch on **Let friends join over the internet** before you press Play. Once the server is up,
the launcher shows a line like `password …; connect [A:1:…]`. Copy it to your friends; they paste it into the CS2 console.
- They come in through Steam's own relay network: nothing to open on your router, and the server doesn't pass on your address.
- The line is a new one after every start: send the current one, with the square brackets.
- The server runs on your PC: when you close CS2, it stops for everyone.

**Save to guides** writes lineups as a CS2 map guide straight into your own CS2 folder
(`game\csgo\annotations\local\uf_<map>\uf_<map>.txt`). Guides are loaded by the game, not by the server,
so they also work without the plugin, in a practice match you start from the game. They show the same
as the plugin: the spot, the aim marker with all steps written out, the lines to stop and throw at.
Walk to the spot to see them.

1. CS2 looks for new guides when it starts: restart it once after the first guide for a map.
2. In CS2: **Play → Practice → the map → Enable Map Guides**, and pick **Local Storage: uf_de_mirage**.
   Pick it again after every start of CS2. Once picked, it also loads on this server.

Saved the guide again while playing? Load it anew in the console, with the name of the *map*:

```
annotation_load de_mirage
```

**Anti-cheat:** the plugin runs only on the separate local server. Your game client stays
unmodified. Don't copy Metamod into your own CS2 folder.

## For developers

| Path | What |
|---|---|
| `src/UtilityFinder.Launcher` | WPF launcher (install, update, Play). `UtilityFinder.exe --shot out.png [--demo]` renders the window to a PNG for UI checks |
| `src/UtilityFinder.Plugin` | CounterStrikeSharp plugin |
| `tests/UtilityFinder.Checks` | self-checks for the parts that don't need CS2 |
| `tools/UtilityFinder.MapTool` | makes the map data from the game's map files; the launcher uses the same code |
| `tools/export_mapdata.py` | the older way, from awpy data; kept for comparing |
| `tools/make_los_reference.py` | awpy sightline samples the self-checks compare against |
| `icons_web` | the throw pictures; friends on the internet load them from here on GitHub |
| `build.ps1` | runs the checks and builds `dist/UtilityFinder.zip` |

You need the .NET 10 SDK. The current CounterStrikeSharp targets .NET 10.

```
dotnet run --project tests/UtilityFinder.Checks
./build.ps1
```

**Map data** (walls, textures, place names, walking routes) isn't in this repository, because it is taken from the
game's own files. The launcher makes it from the server's map files, and again for each map a CS2 update has changed.
The checks need a copy in `mapdata/`, from a CS2 install or the UtilityFinder server:

```
dotnet run --project tools/UtilityFinder.MapTool -c Release -- all <game>/csgo mapdata
```

## Status

The code compiles and the self-checks pass. **None of it has been run against a live CS2
server yet.** See "Implementation status" in [DESIGN.md](DESIGN.md) for what to test first.
