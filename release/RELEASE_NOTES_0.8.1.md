Routes that reverse, help collecting a train, a choice of Fastest or Easiest, and better behaviour with DV Signals.

## New since 0.5.0

- **Routes with reversals.** When there is no direct route, the radio offers one that reverses. It tells you when the train is clear of the points and when to drive back.
- **Collect train.** Choose a standing train and which way you want to leave with it. **Route from job** also lists wagons a job still has to fetch.
- **Fastest or Easiest.** Offered when a route with gentler climbs is available, with time, distance and steepest climb.
- **Keeps right** on double track, except to reach the destination or avoid a very long way round.
- **DV Signals.** Points beyond a red spacing signal on long station tracks are now set. Before, both signals could stay red.
- **Pushing.** Your own wagons or tender in front no longer hold the route. Neither does a vehicle left standing behind you.
- **Clearer log.** `Player.log` shows each route and names the points and red signals behind each hold.

## Tested

Ordinary routes have been played with DV Signals, AI Traffic and Double Track, using this same build. **Collect train and routes with reversals have only been tested offline**, so take those slowly. Multiplayer and DV Live CTC support have also only been checked offline.

AI Traffic does not know your route, so it can still take the track ahead and leave you at a red signal until it has passed.

## Install

1. Install Unity Mod Manager and [CommsRadioAPI 1.0.3](https://github.com/fauxnik/dv-comms-radio-api/releases/tag/v1.0.3).
2. Drop `YetAnotherRouteSetter-0.8.1.zip` into the Mods tab of Unity Mod Manager. Do not unpack it.

If you have a version from before the rename, delete the old `DadsRouteManager` folder from `Mods` first.

SHA-256: `a9ee34264270bfcdb7f7bdb3021bd09258488d824eaa89133b7381f2d727a9de`
