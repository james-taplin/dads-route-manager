# Yet Another Route Setter

Pick a job or a track on the Comms Radio, choose a direction, and the points are set ahead of you as you drive. A small, lightweight route setter for Derail Valley. You still drive the train and watch the signals.

- Routes from your active jobs, including Passenger Jobs and Circle Hauls, or to any station track.
- Your route drawn on the world map, with an optional line along the rails.
- Points change progressively and hold for occupied tracks, plus DV Signals, AI Traffic and DV Live CTC when installed.
- One DLL. The only other mod it needs is CommsRadioAPI.

## Installing 0.5.0

1. Install [Unity Mod Manager](https://www.nexusmods.com/site/mods/21) for Derail Valley.
2. Install [CommsRadioAPI 1.0.3](https://github.com/fauxnik/dv-comms-radio-api/releases/tag/v1.0.3).
3. Download [YetAnotherRouteSetter-0.5.0.zip](https://github.com/james-taplin/dads-route-manager/releases/download/YetAnotherRouteSetter-v0.5.0/YetAnotherRouteSetter-0.5.0.zip) and drop it into the Mods tab of Unity Mod Manager. Do not unpack it.

If you have a version from before the rename, delete the old `DadsRouteManager` folder from `Mods` first. Unity Mod Manager lists the mod as Yet Another Route Setter. Its internal ID is still `DadsRouteManager`, so that Yet Another HUD can find it.

## Using it

1. Select **Yet Another / Route Setter** on the Comms Radio and open the menu.
2. Choose **Route from job** or **Route to track**. Scroll with the mode buttons and select with the trigger.
3. Choose **Start forward** or **Start rearward**. This is the direction from the last locomotive you used. Switching starts immediately.
4. Drive. The radio shows the distance to the destination track and to the next points, and the reason for any hold.

Open **Controls** to pause switching, clear the route, show or hide the map route and the line along the rails, or change the managed distance. Switching carries on when you leave the radio menu. You can also start a route by track ID from the mod's Unity Mod Manager settings.

Jobs follow their current task. When a job moves on, the next leg is planned for you. If there are several destinations to choose from, or the next leg starts in the other direction, select the job again.

### Managed distance

This is how far ahead points are set: 500 m, 1 km, 1.5 km, 2 km, 5 km or Max. The default is 1.5 km, the range within which DV Signals keeps its signals up to date. Max follows the route to the first hold or required change. The choice is saved.

The route ahead is checked every half second, and at most one set of points changes per check. Points closer than 35 m are left alone while you are moving, or closer than 10 m when you are standing still.

### When it holds

- **Occupied track:** any vehicle on the route ahead, or on a track joining the next points.
- **DV Signals:** a red signal does not stop the points up to the next signal from being set, because DV Signals shows red until they are. Unlit signals count as out of use. Your own reservations hold only in multiplayer.
- **AI Traffic and DV Live CTC:** their reservations and locks.

It tries again on every check, so switching resumes once the hold clears. A planned route is not permission to pass a signal.

## Performance

In a one-hour session on the author's PC, set to Max, the mod averaged about 0.02 ms of a 33 ms frame (0.07%). Route checks allocate no memory in offline tests, so they give the garbage collector nothing to clean up. This was one session on one PC. Slower PCs have not been measured.

## Limits

- Built for a locomotive leading its train. When pushing, your own wagons can hold the route.
- Routes do not include turntables or changes of direction. Handle those yourself.
- Multiplayer and DV Live CTC support have only been checked offline, against simulated data.

## Works with

- [Yet Another HUD](https://github.com/james-taplin/dads-route-hud) (formerly Dad's Route HUD) 0.6.2 or later shows the job, destination, distances and switching status.
- Double Track. Where tracks share an ID, the radio lists each one with its length.

## How it was made

James designed, directed and play-tested this mod. Most of the code and documentation was written with AI coding tools, including Claude. The source is all here, with 106 offline checks.

Found a problem? [Open an issue](https://github.com/james-taplin/dads-route-manager/issues) and attach your `Player.log`.

## Building

With an x64 .NET SDK and .NET Framework 4.8 targeting support, run these commands from the checkout. Supply your game directory with the radio API installed.

```powershell
dotnet build YetAnotherRouteSetter.csproj -c Release '-p:GamePath=B:\SteamLibrary\steamapps\common\Derail Valley'
dotnet run --project tests/Checks.csproj -c Release
```

The mod folder is named `YetAnotherRouteSetter` and contains `Info.json` and `YetAnotherRouteSetter.dll` from `bin/Release/net48`. Game and third-party binaries are excluded from this repository.
