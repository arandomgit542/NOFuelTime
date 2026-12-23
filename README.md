WARNING 100% AI CODED

NOFuelTime 1.4.1
Flight time left on fuel, for Nuclear Option 0.35

Displays Fuel Time based on current consumption and total distance travelled in KM or Mi on current flight (resets when swapping aircarft)

WHAT IT DOES
Shows how long your fuel will last, just under the fuel gauge on the HUD.
The time is your fuel divided by what your engines are burning at this moment,
with no averaging, so it changes as soon as the throttle does.
Fuel lost any other way than through the engines is not predicted.
From one hour up it shows hours and minutes, for example 1H:30.
Under an hour it shows minutes and seconds.
--:-- means no fuel is being used.
Under the time is the distance you have covered over the ground this flight.
It starts again when you get a new aircraft, and stops counting at 999.
It hides when the game's gauges are switched off.

INSTALL
1. Install BepInEx 5 (64-bit) into the Nuclear Option folder and run the game once.
2. Copy the DLL from here into BepInEx/plugins.

SETTINGS  (BepInEx/config/nofueltime.cfg, created on first run)
  ShowDistanceTravelled  false hides the distance line (default true)
  DistanceUnit    Kilometres or Miles (default Kilometres)
  Size            text size compared with the FUEL label (default 1)
  MoveRight       move the text right, negative for left (default 0)
  MoveDown        move the text down, negative for up (default 0)

UNINSTALL
Delete BepInEx/plugins/NOFuelTime
