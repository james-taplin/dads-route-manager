# Yet Another Route Setter

A Comms Radio route planner for manually driven trains in Derail Valley. Select a job or destination track, then choose a direction to start progressive switching. You drive the train and observe signals.

## Installing the published 0.4.1 build

Download [YetAnotherRouteSetter-0.4.1.zip](https://github.com/james-taplin/dads-route-manager/releases/download/YetAnotherRouteSetter-v0.4.1/YetAnotherRouteSetter-0.4.1.zip) and install it with Unity Mod Manager. When upgrading, remove the previous version first. Both versions use the same internal mod ID for HUD compatibility.

In 0.4.1, preview a route and choose **Controls → Enable switching**. The instructions below cover 0.4.2.

## Using the radio and map in 0.4.2

For layouts such as Double Track 2.2.0, the radio lists separate tracks sharing a destination ID with their lengths and selection numbers. The route overlay uses the geographic world map. Double Track handles its own schematic route and station booklets.

Start a route to see the remaining planned path on the world map. Use **Controls → Hide map route** to turn it off independently of the guidance line along the rails. With Dad's Route HUD 0.6.2, the train's HUD also shows the selected job, destination, distance, next points and switching status. Cyan marks the plan, including any sections where NPC traffic has priority.

Requires Unity Mod Manager and CommsRadioAPI 1.0.3. Dad's Route HUD is optional. Gameplay validation is pending. The offline fixtures exercise simulated jobs, track connections, signals and traffic reservations.

1. Select **Yet Another Route Setter** on the radio and open the menu.
2. Choose **Route from job** or **Route to track**. Use the mode buttons to scroll and the trigger to select.
3. Choose **Start forward** or **Start rearward** from the last locomotive. Switching starts immediately.
4. Under **Controls**, use **Pause switching** or **Clear route** to stop automatic point changes. Leaving the radio menu keeps switching active.

Every half second the mod checks the route ahead without a distance limit. It changes at most one junction per check. Once traffic clears and all protections permit, the next required points can change even kilometres away. Points less than 35 m ahead cannot be changed automatically.

The radio shows distances to the destination track entrance and next points. Select **Controls → Show route line** to see up to 500 metres of the planned path in cyan. It follows the intended route even when signals or traffic hold switching.

Jobs follow current task destinations, including Passenger Jobs and Circle Hauls. Choose between parallel shunting destinations. When the next leg needs a different starting direction, select the job again and start from the other end.

The planner checks physical occupancy and reads optional DV Signals, AI Traffic and DV Live CTC reservations. A planned path does not grant movement authority. The initial implementation assumes a leading locomotive, skips turntables and requires manual handling of reversals.

## Building

With an x64 .NET SDK and .NET Framework 4.8 targeting support, run these commands from the checkout. Supply your game directory with the radio API installed.

```powershell
dotnet build YetAnotherRouteSetter.csproj -c Release '-p:GamePath=B:\SteamLibrary\steamapps\common\Derail Valley'
dotnet run --project tests/Checks.csproj -c Release
```

The mod folder is named `YetAnotherRouteSetter` and contains `Info.json` and `YetAnotherRouteSetter.dll` from `bin/Release/net48`. Game and third-party binaries are excluded from this repository.
