# Hearth Sense

**Press F8 at anything in your base and find out why it isn't working, and how to fix it.**

![Hearth Sense. Something in your base isn't working? Look at it and press F8. It tells you why, and how to fix it.](https://raw.githubusercontent.com/Alcan4/Hearth-Sense/main/docs/pictures/title.jpg)

!["My fire keeps going out." Arrows show the smoke. A floor above the fire glows red because it holds the smoke down, and a big arrow shows where to cut a vent. With a vent the arrows turn green.](https://raw.githubusercontent.com/Alcan4/Hearth-Sense/main/docs/pictures/fire-goes-out.jpg)

!["The fermenter does nothing." Red rays show where the weather gets in. Hearth Sense says: No roof, brewing restarts every 10 seconds. Build a roof over it.](https://raw.githubusercontent.com/Alcan4/Hearth-Sense/main/docs/pictures/fermenter.jpg)

!["Will this roof hold?" Building pieces are coloured by their support, from blue on the ground to red when about to fall. With the hammer out you see what carries a piece, the weak link, how many more fit, and the best fix.](https://raw.githubusercontent.com/Alcan4/Hearth-Sense/main/docs/pictures/roof-falls.jpg)

![Smoke colours. Green: it leaves the building. Yellow: it thins out in time, or leaves through a hole that also lets rain in. Red: it is trapped and smothers the fire.](https://raw.githubusercontent.com/Alcan4/Hearth-Sense/main/docs/pictures/smoke.jpg)

![F8 at something shows what is wrong for 20 seconds. F8 again stops it. F8 with nothing in view checks the whole area. Hold F8 to always show details. It also checks a spot before you build, and marks why something collapsed.](https://raw.githubusercontent.com/Alcan4/Hearth-Sense/main/docs/pictures/one-key.jpg)

![It checks fires and torches, fermenters, smelters, kilns, mills and wheels, crafting stations, beds, beehives, crops, taming and breeding, portals, carts and ships, and build pieces.](https://raw.githubusercontent.com/Alcan4/Hearth-Sense/main/docs/pictures/checks.jpg)

## Installation

Needs [BepInExPack Valheim](https://valheim.hexium.gg/mods/denikson/BepInExPack_Valheim). Install Hearth Sense with a mod manager, or put
`HearthSense.dll` into `BepInEx/plugins/HearthSense`.

It only runs on your own PC. The server and the other players don't need it.

## Configuration

Every check, colour, time and key is in `BepInEx/config/xyz.alcan.hearthsense.cfg`. Changes apply right away.

## Compatibility

All optional:

- **Overseer** gets a Problems tab that lists what isn't working in the whole base.
- **Comfort Tweaks:** Hearth Sense leaves checking beds to it. You can change that in the config.

<details>
<summary><b>Performance</b></summary>

Next to nothing runs while you aren't using it. The smoke simulation works in small slices of 0.6 ms per frame, which you can change with
**Simulation Time Per Frame**.

</details>

<details>
<summary><b>Languages</b></summary>

English and German.

</details>
