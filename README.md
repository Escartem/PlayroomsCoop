# Playrooms Coop

Tired of collecting your balls alone ? Invite your friends !

## Installing

Every player needs this, with the same version of the mod:

1. Install **BepInEx 6 for Unity IL2CPP, x64**, build 794 or higher, from [builds.bepinex.dev](https://builds.bepinex.dev/projects/bepinex_be):
   unpack it into the game's folder, next to `Playrooms.exe`.
2. Start the game once and close it again. The first start takes a few minutes.
3. Download the latest version of the mod and extract it into the mod's folder to `BepInEx\plugins\PlayroomsCoop`.

The folder has to contain `relay.txt` with the address of a relay, a small server that connects the players. One person sets it up once, see [relay/README.md](relay/README.md), for a free setup example.

## Playing

**The host** loads a game, normal or Christmas, uses the computer in it and opens **Coop.exe** on its desktop to create a room.

![img](https://bin.escartem.moe/2026/12/25/OSc1sXyG8qeHh04Q.gif)

**Everyone else** stays in the main menu and clicks **Join Co-op** and enters the code. To leave, go to the main menu.

![img](https://bin.escartem.moe/2026/12/25/ZsO5N8gJBPQIjjFi.gif)

The game only saves when a day ends. If the host quits earlier, everyone loses what they did that day, just like alone.
When the host goes to the main menu, the room closes. For another round, open a new one. The door between the normal game
and the event keeps it open: only the host can go through, and the others follow by themselves.

After a death, everyone has to press a key before the day starts over.

There is also a plain panel for tests, on **Shift+F8**. It's keyboard only, and still works if a game update breaks the
windows. While it's open, the game doesn't react to the keyboard.

| Key | |
|---|---|
| F9 | Host a room, or leave it |
| letters | Type a friend's code to join |
| Ctrl+C, Ctrl+V | Copy your room's code, paste a friend's |
| F7 | Change your name, F7 again saves it |
| F6 | Change how the others see you |
| F10 | Try it alone |
| F11 | Try a temporary copy of your current world |

## Settings

In `BepInEx\config\playrooms.coop.cfg`, which appears after the first start. The game reads it when it starts.

| Setting | Default | |
|---|---|---|
| `Name` | `Player` | Your name |
| `Model` | `tachyon` | How the others see you: a folder in `models`, or empty for a capsule |
| `MonsterNames` | `true` | Shows above other players' elves who they hunt |
| `ShowActions` | `false` | Shows above other players what they hold and do |
| `Id` | made up | Your statistics in a host's world are kept under it, so you can change your name |
| `Blinding` | `true` | Your screen turns white when someone points a flashlight at your face |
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

This also installs the mod, with the `models`, and your `relay.txt` if it's there. Two properties change the folders:

```
dotnet build -c Release -p:GameDir="D:/Games/Playrooms/" -p:PluginDir="D:/somewhere/else/"
```

## Player models

There are three, `tachyon`, `arlecchino` and `hazmat`, see [Credits](#credits). To add one you need Blender, a character with
a Biped (`Bip001`) or Unreal skeleton as a `.blend` with packed textures, and animations: either those of a model that's already here, or files for a Biped skeleton. `convert_anims.py` lists the files and frames it expects.

```
blender --background --factory-startup --disable-autoexec --python tools/convert_model.py -- <model.blend> models/<name>
blender --background --factory-startup --disable-autoexec --python tools/convert_anims.py -- <models/arlecchino, or folder with animations> models/<name>
```

Build again, and it can be picked under "Look". Whoever doesn't have a player's model sees another one instead.

## Notes

- Guests play in the host's world, with everything shared. The world they play in is a temporary copy, so their own saves aren't touched. Only the host's game saves.
- In christmas mode, everyone is hunted by their own elves and sees those of the others. If one player is caught, the
  day starts over for all.
-  You can push other players around because that's way funnier like this :3
- This was made and tested for Normal mode.
- **stats.exe** on the computer has a button for who did what: everyone, each player, or the robots and vacuums. It's kept in the host's save.

## Tests

They use the mod's real source files but not the game. Run them in their folders:

| Folder | Command | |
|---|---|---|
| `tests/numbers` | `dotnet run` | Shared money and upgrades, drawing boards, players bumping into each other, and statistics. Add a save and its profile to test packing them too |
| `tests/network` | `dotnet run -- udp` or `clock` or `relay <address>` | Connections and smooth playback |
| `tests/parcels` | `dotnet run -- udp` or `relay <address>` | Sending a world to a guest who is loading |
| `tests/poses` | `dotnet run -- <model folder> [<output>]` | Animation, cloth, and where a flashlight blinds. `render.py` draws the output |

For the relay tests, [run one locally](relay/README.md#running-it-locally).

## Troubleshooting

Note that this was made for version 1.0.9 of the game, it may not be updated for the latest one.

| Problem | |
|---|---|
| The co-op window says that rooms need the relay's address | `relay.txt` is missing in `BepInEx\plugins\PlayroomsCoop`, or it's empty |
| The relay refused the address | It has to end with the key, see [relay/README.md](relay/README.md#troubleshooting) |
| There is no "Join Co-op" or Coop.exe | Look in `BepInEx\LogOutput.log` for `Playrooms Coop`. If it isn't there, BepInEx or the folder is in the wrong place |
| Something isn't shared | Look in the same file for `[Error` and `[world]` |

## Credits

- **Agnes Tachyon:** [model](https://sketchfab.com/3d-models/agnes-tachyon-uma-musume-9dbffc123efb40b6b2fcdabe5c648b50) by
  Alexandra, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), converted for the mod
- **Arlecchino:** miHoyo Co., Ltd.
- **Hazmat:** [model](https://sketchfab.com/3d-models/class-a-nbc-hazmat-53a11dd1a17e4e36a432e0ffaa6e5d6d) by implied, converted for the mod
- **Animations** of all: miHoyo Co., Ltd.
