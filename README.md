# Yet Another Route Setter

Pick a job or a track on the Comms Radio, choose a direction, and the points are set ahead of you as you drive. A small, lightweight route setter for Derail Valley. You still drive the train and watch the signals.

- Routes from your active jobs, including Passenger Jobs and Circle Hauls, or to any station track.
- Your route drawn on the world map, with an optional line along the rails.
- Points change progressively and hold for occupied tracks, plus DV Signals, AI Traffic and DV Live CTC when installed.
- One DLL. The only other mod it needs is CommsRadioAPI.

## Installing 0.8.1

1. Install [Unity Mod Manager](https://www.nexusmods.com/site/mods/21) for Derail Valley.
2. Install [CommsRadioAPI 1.0.3](https://github.com/fauxnik/dv-comms-radio-api/releases/tag/v1.0.3).
3. Download [YetAnotherRouteSetter-0.8.1.zip](https://github.com/james-taplin/dads-route-manager/releases/download/YetAnotherRouteSetter-v0.8.1/YetAnotherRouteSetter-0.8.1.zip) and drop it into the Mods tab of Unity Mod Manager. Do not unpack it.

If you have a version from before the rename, delete the old `DadsRouteManager` folder from `Mods` first. Unity Mod Manager lists the mod as Yet Another Route Setter. Its internal ID is still `DadsRouteManager`, so that Yet Another HUD can find it.

## New in 0.8.1

Ordinary routes have been played with DV Signals, AI Traffic and Double Track. **Collect train** and routes with reversals have only been tested offline, so take those slowly and report anything odd.

- **Collect train.** Choose **Collect train** on the radio, then a station and a standing train. The radio offers the ways to couple to it, best first: which way you will leave, the number of stops, the distance and time, and which way to start. "Leave south-west" puts your locomotive in front. "Leave south-west in reverse" leaves it facing the train, and is offered only if it saves a stop. **Route from job** also lists the wagons a job still has to fetch, and picks the end that leads to their destination.
- **Routes with reversals.** When there is no direct route from either end of the train, the radio offers one that reverses, as often as it needs to. Choose **Start route**, drive past the points until the radio says the train is clear, stop, then drive back the other way. The points for the next move are set once you have stopped. Direct routes are always preferred. The planner keeps clear of parked vehicles.
- **Fastest or Easiest.** When a route with gentler climbs is available, the radio offers both with their time, distance and steepest climb. Fastest allows for the speed limits of the curves. Easiest avoids steep climbs. If one route is best for both, it starts at once. The later stops of a job keep your choice.
- **Keeping right.** On double track, both choices run on the right. A route uses the left-hand line only to reach its destination or to avoid a very long way round. This needs Double Track, because the game itself has almost no double line.
- **A useful log.** `Player.log` shows each planned route, your choice, every set of points changed, each hold and how the route ended. It names the points and the red signals involved.
- **Points beyond spacing signals.** DV Signals puts extra signals on long station tracks. A red one no longer stops the points beyond it from being set.
- **Pushing.** Routes start from the leading vehicle, not the locomotive, so your own wagons or tender in front no longer hold the route.
- **Leaving wagons behind.** A vehicle standing behind you on the track you are leaving no longer holds the route. A moving one still does.

When you collect a train, DV Signals shows red in front of it, because its track is occupied. The points up to the next signal are still set, but the route is not permission to pass that signal. Go on only if you are sure that the way is clear, and couple slowly. Nothing stops you automatically.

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
- **DV Signals:** a red signal does not stop the points up to the next main signal from being set, because DV Signals shows red until they are. Unlit signals count as out of use. Your own reservations hold only in multiplayer.
- **AI Traffic and DV Live CTC:** their reservations and locks.

It tries again on every check, so switching resumes once the hold clears. A planned route is not permission to pass a signal.

## Performance

In a one-hour session with 0.5.0 on the author's PC, set to Max, the mod averaged about 0.02 ms of a 33 ms frame (0.07%). Route checks allocate no memory in offline tests, so they give the garbage collector nothing to clean up. This was one session on one PC. Slower PCs have not been measured.

## Limits

- Routes do not include turntables. Handle those yourself.
- AI Traffic does not know your route, so it can take the track ahead and leave you at a red signal until it has passed.
- Multiplayer and DV Live CTC support have only been checked offline, against simulated data.

## Works with

- [Yet Another HUD](https://github.com/james-taplin/dads-route-hud) (formerly Dad's Route HUD) 0.6.2 or later shows the job, destination, distances and switching status.
- Double Track. Where tracks share an ID, the radio lists each one with its length.

## How it was made

James designed, directed and play-tested this mod. Most of the code and documentation was written with AI coding tools, including Claude. The source is all here, with 261 offline checks.

Found a problem? [Open an issue](https://github.com/james-taplin/dads-route-manager/issues) and attach your `Player.log`.

## Building

With an x64 .NET SDK and .NET Framework 4.8 targeting support, run these commands from the checkout. Supply your game directory with the radio API installed.

```powershell
dotnet build YetAnotherRouteSetter.csproj -c Release '-p:GamePath=B:\SteamLibrary\steamapps\common\Derail Valley'
dotnet run --project tests/Checks.csproj -c Release
dotnet run --project tests/compare/Compare.csproj -c Release -- trips 0 5000
dotnet run --project tests/compare/Compare.csproj -c Release -- collect 0 3000
```

The third command drives trains over random layouts and checks every reversal. The fourth couples to standing trains. The last one is optional. It copies the track map out of your installed game, with Double Track applied, so that the checks also run on the real network. That copy is game data, so keep it out of Git. The mod folder is named `YetAnotherRouteSetter` and contains `Info.json` and `YetAnotherRouteSetter.dll` from `bin/Release/net48`. Game and third-party binaries are excluded from this repository.
