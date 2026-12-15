# HA AOD Panel

[![Release](https://img.shields.io/github/v/release/sashko2000/ha-aod-panel)](https://github.com/sashko2000/ha-aod-panel/releases/latest)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

Shows a Home Assistant dashboard on top of Samsung's Always On Display. The layout is an ordinary
Lovelace dashboard that you edit in the Home Assistant UI; the phone only draws it.

<img src="docs/aod.png" width="300" alt="The panel on the Always On Display under the system clock">

Tested on a Galaxy Z Flip 4 (One UI 8.0, Android 16), inner screen, standing on a charger as a
small status panel. The system AOD keeps working: its clock, its burn-in shifting and its
power saving. The panel is refreshed when the AOD refreshes its clock, once a minute on One UI.

## How it works

An accessibility service holds a transparent, non-touchable overlay window with a `SurfaceView`.
Ordinary windows are not redrawn while the display dozes, but a `SurfaceView` canvas drawn by hand
is, so the frame drawn a moment before the AOD refresh ends up on screen. When the screen is on the
canvas is empty and touches pass through. No root, no Samsung APIs.

Data comes over the Home Assistant WebSocket API: the dashboard config (`lovelace/config`), a
subscription to the entities the dashboard uses, and a `lovelace_updated` subscription so that an
edit in the dashboard editor shows up on the phone within a minute.

The One UI clock slowly wanders over the AOD to protect the OLED (hundreds of pixels over a day).
At the moment the AOD wakes up to redraw its clock, the service takes a screenshot of the system AOD
window alone (accessibility API, `takeScreenshotOfWindow`, Android 14+), finds the bottom edge of the
clock and moves the panel 60 px below it within the same refresh. On Android 11-13 it clears its own
frame and screenshots the whole screen once a minute instead (up to a minute behind the clock).
Window text is not read; the window list is only used to find the SystemUI window.

## Supported cards

| Card | On the AOD |
|---|---|
| `gauge` | ring with the value in %, `severity` colors. `name` set to an entity shows that entity's value next to the ring; `name: entity\|charging\|discharging\|idle` also picks one of the three words by the sign of the value (green / amber / gray) |
| `tile`, `entity`, `sensor` | big value with a small label and an icon; `state_content: temperature` (or `attribute:`) shows an attribute instead of the state. Two in a row when `grid_options.columns` is 6 or less |
| `entities` | one thin bar per entity, for 0–100 values such as battery levels. If a `sensor.battery_state_*` entity exists for a `sensor.battery_level_*`, `charging` makes the bar green with a lightning mark. ≤ 40 % amber, ≤ 15 % red. A `divider` row draws a line |
| `heading` | small spaced label |
| `markdown` | one line of text, rendered by Home Assistant (Jinja templates work). Frozen when the connection is lost |
| `vertical-stack`, `horizontal-stack`, `grid` | flattened, their cards are drawn in order |

With [HA AOD Cards](https://github.com/sashko2000/ha-aod-cards) installed, the same blocks get proper editor
fields: `custom:aod-ring` (unit, decimals, `thresholds` as `[{from, color}]`, words by sign), `custom:aod-value`
(unit, decimals, thresholds), `custom:aod-bars` (`low` / `warn` thresholds, `state_entity` per row), `custom:aod-text`,
`custom:aod-heading`, `custom:aod-divider`. The cards also render a matching preview in the browser.

Everything else is ignored, so the same dashboard can also hold cards meant for a browser.
Icons: a handful of `mdi:` names are drawn (home, pine-tree, thermometer, water, sun, fire); other
icons become a dot. Colors in `severity`: red, yellow/amber/orange, green, blue.

See `examples/dashboard-aod.yaml`.

## Install from the APK

1. Download `io.github.sashko2000.haaodpanel-Signed.apk` from the
   [latest release](https://github.com/sashko2000/ha-aod-panel/releases/latest) on the phone and open it; allow
   installs from the browser when asked.
2. In Home Assistant create a dashboard (Settings → Dashboards → Add dashboard → New dashboard from scratch),
   give it the url `dashboard-aod`, open its raw configuration editor (⋮ → Raw configuration editor), paste
   `examples/dashboard-aod.yaml` and replace the entities with yours. Optional: install
   [HA AOD Cards](https://github.com/sashko2000/ha-aod-cards) for a visual editor with units, colors and words.
3. Create a long-lived access token: click your user name at the bottom left → Security → Long-lived access
   tokens → Create.
4. Open the app, type the Home Assistant address (for example `http://192.168.1.10:8123`) and the token, Save.
5. Tap "Accessibility → HA AOD Panel", find **HA AOD Panel** under installed apps and turn it on. Android 13+
   first refuses this for sideloaded apps: open the app's info page (long-press its icon → ⓘ), tap ⋮ at the
   top right → **Allow restricted settings**, then try again.
6. The status line in the app should read "Service running, HA connected, N blocks". Turn on Always On
   Display in the phone's settings ("Show always") and lock the phone.

## Build from source

Requirements: .NET 10 SDK with the `maui-android` workload (or Visual Studio with the .NET MAUI
workload), Android SDK with `adb`, a phone with wireless debugging enabled.

1. In Home Assistant create a dashboard with the url path `dashboard-aod` (or any other, set it in
   the app), paste `examples/dashboard-aod.yaml` into its raw configuration editor and replace the
   entities with yours. Create a long-lived access token for the user the phone will use
   (profile → Security).
2. Pair the phone over wireless debugging (`adb pair`, `adb connect`).
3. `aod-install.bat` builds, installs, enables the accessibility service and opens the app.
   Android turns the service off after every reinstall; the script turns it back on.
4. `aod-config.bat http://ha-address:8123` asks for the token and sends it to the phone. The token is
   kept in the app's private preferences and never written to a file on the computer. You can also
   type the address and token in the app.
5. The app's status line should read "Service running, HA connected, N blocks".
6. Turn on Always On Display in the phone's settings ("Show always"); lock the phone.

Checks: `aod-preview.bat` shows the panel for 10 s with the screen on and saves a screenshot,
`aod-shot.bat` locks the phone, waits for the AOD refresh and saves a screenshot of the real AOD.
Logs: `adb logcat -s HaAodPanel`, or the bottom of the app's settings page.

## Release build

1. Once: `aod-keygen.bat C:\keys\ha-aod-panel.jks` creates the signing key (keep the file and the password outside
   the repository and back them up; updates must be signed with the same key).
2. `aod-release.bat C:\keys\ha-aod-panel.jks` asks for the password and builds `release\*-Signed.apk` (GitHub
   release, installs without a computer) and `release\*-Signed.aab` (Google Play).

The password is read into the environment of that window only; the project file holds no secrets.

## Settings in the app

Address and token, dashboard url path and view path, show on AOD, brightness, panel top and bottom
(% of screen height), "stay below the AOD clock" (on by default; then "panel top" only applies until the
clock has been found), scale, hide at night (from / to, hours).
Interface in English and Russian (follows the system language).

## Burn-in and power

Black background, nothing but text, rings and thin lines is lit; muted colors for the bars.
The panel shifts by a few pixels every minute. At night it can be hidden entirely. The frame is
redrawn at most every 5 s and 2 s before each full minute; the phone's own AOD power mode stays in
effect, so the extra consumption is a fraction of a watt.

## Known limits

- The AOD shows a new frame only when it refreshes itself (once a minute on One UI), so the panel is
  up to a minute behind Home Assistant.
- One UI only: other vendors' AOD may not composite accessibility overlays at all.
- The clock is found by brightness (the lowest bright band in the upper 60 % of the screen), so an AOD
  wallpaper or a GIF clock can confuse it: turn "stay below the AOD clock" off and set "panel top" by hand.
- One UI moves the clock by up to a few hundred pixels about every 10 minutes. On Android 14+ the panel
  moves in the same refresh; on Android 11-13 the clock may sit where the panel was for up to a minute.

## License

MIT.

## Versions

- 3.0 (2026-12-13): layout from a Lovelace dashboard; built-in cards gauge, tile, entities, heading, markdown.
- 3.1 (2026-12-13): HA AOD Cards support (custom:aod-*): units, decimals, color thresholds, bar thresholds.
- 3.2 (2026-12-14): the panel follows the wandering One UI clock (accessibility screenshot once a minute).
- 3.3 (2026-12-15): clock tracking recovers if a screenshot never answers (after a reboot), brightness
  threshold relative to the AOD brightness, the panel moves in the same AOD refresh as the clock
  (screenshot of the AOD window alone); no false "Subscription not found" error after a reconnect.

## Support

If this project saved you some time, you can buy me a coffee:

[![Buy Me a Coffee](https://img.shields.io/badge/Buy%20me%20a%20coffee-FFDD00?logo=buymeacoffee&logoColor=black)](https://buymeacoffee.com/sashko2000)
