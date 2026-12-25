# Playrooms Coop

An unofficial co-op mod for the Christmas version of Playrooms, a game by Two Pixels. Up to four players share one
world. It runs on BepInEx and has no connection to the developers.

## What it does

- **Rooms with a code.** The host opens a room, the others type its code. Nobody has to open a port.
- **One world.** Guests play in the host's world, with shared money, upgrades and progress. Balls, gifts, robots, vacuums,
  doors, chairs, coffee and fruit are shared too.
- **Safe saves.** Guests play in a temporary copy, so their own saves aren't touched. Only the host's game saves.
- **Your own monsters.** Everyone is hunted by their own elves and sees those of the others. If one player is caught, the
  day starts over for all.
- **Animated players.** You see what the others hold and do.

It's made for Normal mode. The candy shop hasn't been tested for guests.

## Installing

Every player needs this, with the same version of the mod:

1. Install **BepInEx 6 for Unity IL2CPP, x64**, build 794, from [builds.bepinex.dev](https://builds.bepinex.dev/projects/bepinex_be):
   unpack it into the game's folder, next to `Playrooms.exe`.
2. Start the game once and close it again. The first start takes a few minutes.
3. Copy the mod's folder to `BepInEx\plugins\PlayroomsCoop`.

The folder has to contain `relay.txt` with the address of a relay, a small free server that connects the players. One
person sets it up once, see [relay/README.md](relay/README.md), and gives the folder to the others.

## Playing

Press **F8** for the co-op panel. While it's open, the game doesn't react to the keyboard.

| Key | |
|---|---|
| F9 | Host a room, or leave it |
| letters | Type a friend's code to join |
| Ctrl+C, Ctrl+V | Copy your room's code, paste a friend's |
| F7 | Change your name, F7 again saves it |
| F6 | Change how the others see you |
| F10 | Try it alone: a copy of you follows three seconds behind |
| F11 | Try a temporary copy of your current world |

The host continues their Christmas run. Guests join from the main menu and enter the world as soon as it has arrived.

The game only saves when a day ends. If the host quits earlier, everyone loses what they did that day, just like alone.

## Settings

In `BepInEx\config\playrooms.coop.cfg`, which appears after the first start. The game reads it when it starts.

| Setting | Default | |
|---|---|---|
| `Name` | `Player` | Your name |
| `Model` | `tachyon` | How the others see you: a folder in `models`, or empty for a capsule |
| `MonsterNames` | `true` | Shows above other players' elves who they hunt |
| `ShowActions` | `false` | Shows above other players what they hold and do |
| `LogGameEvents` | `false` | Logs what the game does, for development |
| `Mode`, `Address`, `Port`, `Password` | `Off` | Connects directly over UDP instead of through a relay |

To connect directly, the host sets `Mode = Host` and forwards the UDP port, or everyone uses the same VPN. The others set
`Mode = Join` and the host's `Address`.

## Building

You need the .NET SDK, and the game with BepInEx, started at least once. Clone this repository into the game's folder and
close the game, then run in the repository:

```
dotnet build -c Release
```

This also installs the mod, with your `relay.txt` and `models` if they're there. Two properties change the folders:

```
dotnet build -c Release -p:GameDir="D:/Games/Playrooms/" -p:PluginDir="D:/somewhere/else/"
```

| Folder | |
|---|---|
| `src/Net` | Connections, and what each player sends |
| `src/Players` | Reading your own player, drawing the others |
| `src/Models` | Models, animation and cloth |
| `src/World` | The shared world. `Parts` has one class per kind of thing, `Numbers` is money, upgrades and statistics |
| `src/Hooks` | The places where the mod hooks into the game |
| `src/Diagnostics` | Logging for development, off by default |
| `relay` | The Cloudflare Worker that connects the players |
| `tests` | Tests that run without the game |
| `tools` | Model converters, and scripts for analysing the game |

## Player models

The repository has no models, because the characters belong to others. Without one, players are capsules.

To add one you need Blender, a character with a Biped (`Bip001`) skeleton as a `.blend` with packed textures, and
animations for the same kind of skeleton. `convert_anims.py` lists the files and frames it expects.

```
blender --background --factory-startup --disable-autoexec --python tools/convert_model.py -- <model.blend> models/<name>
blender --background --factory-startup --disable-autoexec --python tools/convert_anims.py -- <folder with animations> models/<name>
```

Build again, and it can be picked with F6. Whoever doesn't have a player's model sees another one instead.

## Tests

They use the mod's real source files but not the game. Run them in their folders:

| Folder | Command | |
|---|---|---|
| `tests/numbers` | `dotnet run` | Shared money and upgrades. Add a save and its profile to test packing them too |
| `tests/network` | `dotnet run -- udp` or `clock` or `relay <address>` | Connections and smooth playback |
| `tests/parcels` | `dotnet run -- udp` or `relay <address>` | Sending a world to a guest who is loading |
| `tests/poses` | `dotnet run -- <model folder> [<output>]` | Animation and cloth. `render.py` draws the output |

For the relay tests, [run one locally](relay/README.md#running-it-locally).

## Troubleshooting

Note that this was made for version 1.0.9 of the game, it may not be updated for the latest one.

| Problem | |
|---|---|
| The panel says that rooms need the relay's address | `relay.txt` is missing in `BepInEx\plugins\PlayroomsCoop`, or it's empty |
| The relay refused the address | It has to end with the key, see [relay/README.md](relay/README.md#troubleshooting) |
| The host has a different version of the mod | Copy the host's `PlayroomsCoop` folder |
| F8 does nothing | Look in `BepInEx\LogOutput.log` for `Playrooms Coop`. If it isn't there, BepInEx or the folder is in the wrong place |
| Something isn't shared | Look in the same file for `[Error` and `[world]` |
