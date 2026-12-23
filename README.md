# Crow Country — Native ARM64 PortMaster Port

Native **ARM64 Linux** PortMaster port of **Crow Country** (by SFB Games, Unity `2022.3.49f1` Mono) targeting 64-bit ARM handhelds such as **Anbernic RG Vita PRO (ROCKNIX, RK3576 / Mali-G52, 1080p OLED)**.

Runs natively on ARM64 via [wild1walker/portmaster-unity](https://github.com/wild1walker/portmaster-unity) (`ua_host` + `libil2cpp_mono.so` + ARM64 Unity `2022.3` Mono JIT + `HLSLcc` DX11→GLES3 shader translation + ASTC textures) — **no Wine, no Box64, no Android OS**.

> **No game files included.** You must supply your own legally owned Windows GOG or Steam copy of *Crow Country*. No copyrighted game assets, artwork, or proprietary Unity binaries (`libunity.so`, `libmain.so`) are hosted in this repository or its releases.

## Features & Fixes

- **Full native PS1-style 3D rendering:** All 80/82 shaders (including SFB Games' custom `SFB/CC01GrainCRTBrown`, `SFB/CC02RedDitherPoster`, `SFB/CC03BlurChromatic`, and `SFB/CC04NoiseColourVignette` CRT/dithering passes) translated cleanly from Direct3D 11 to OpenGL ES 3.00, preserving full original lighting, flashlight, and shadows.
- **GLES3 shadow & UI shader fixes ([`patches/portmaster-unity-gles3-fixes.patch`](patches/portmaster-unity-gles3-fixes.patch)):**
  - Rewrites Direct3D 11 `UNITY_REVERSED_Z` idioms (`SHADOWCASTER` linear bias clamping & near-plane pancaking, `Hidden/Internal-ScreenSpaceShadows` depth/cascade-Z reconstruction, and `SHADOWS_CUBE` point light shadow depth) to standard non-reversed GLES3 Z — eliminating black shadow-acne banding on 3D floors and walls.
  - Switches both copies of `Unlit/UIPixelate` (`globalgamemanagers.assets` and the Addressables UI bundle) from hardcoded `ZTest LEqual` to `ZTest [unity_GUIZTestMode]` so all menu panels, pause/load/settings frames, inventory highlights, and selection boxes render properly on GLES3.
- **24-bit depth buffer & Z-fighting elimination:** [`CrowPatcher`](tools/CrowPatcher/Program.cs) upgrades `CrowCountryCamEffect`'s 3D camera render targets (`camRenderTexture1` & `camRenderTexture2`) from `depth = 0` (16-bit fallback on GLES3) to a full **24-bit depth buffer** and raises the 15 m telephoto gameplay camera's `nearClipPlane` from `0.1` to `1.0`, eliminating Z-fighting on closely spaced diorama walls and void masks.
- **Mobile GPU & CPU optimization (locked 60 FPS on RG Vita PRO, including heavy multi-light rooms like Lounge):**
  - Scales intermediate 3D/CRT render targets (`1248x702` → `624x351`, still 1.5× supersampled over the game's `416x234` PS1 output) and enables SFB Games' official Switch shader fast path (`_switch = 1.0`).
  - [`CrowRuntime`](tools/CrowRuntime/CrowPortOptimizer.cs) tunes `QualitySettings` for mobile GLES3 (`ShadowResolution.Medium` 1024 px, `pixelLightCount = 2`, `shadowDistance` clamped to camera `farClipPlane + 2 m`) and keeps shadows on the strongest key light in rooms with multiple simultaneous shadow casters (~36% fewer `glDrawElements` calls and -30% FBO switches with visually identical lighting and shadows).
  - Enables `UA_PRESENT_THREAD=1` and `UA_GL_REC=thread` in `port.env` to offload Mali GLES3 command submission and swapchain scaling onto dedicated threads, alongside `1280x720` swapchain/UI rendering on `>720p` displays (all configurable in `port.env`).
- **Full native gamepad support:** Rewired patched for Unity Android input (`rewired-android`) with `"Xbox Wireless Controller"` identity and native Xbox ABXY UI prompts.
- **Full BGM & Addressables support:** [`tools/patch_catalog.py`](tools/patch_catalog.py) zeroes stale AssetBundle CRCs in Addressables `catalog.json` (preserving exact UTF-16LE offsets) so the 67 MB BGM and UI/character bundles load with zero errors.
- **Offline GOG & Steam bypass:** [`CrowPatcher`](tools/CrowPatcher/Program.cs) cleanly neutralizes `GOGAPI`, `GogGalaxyManager`, `SteamworksAPI`, and desktop-only `Screen.SetResolution` calls.
- **Low memory footprint:** ASTC 4×4 textures + compressed-in-memory audio keep gameplay RAM around **~500–550 MiB PSS** (`0 MiB` swap).

## Controls

Crow Country uses its native gamepad controls through Rewired (both classic Tank Controls and Modern Analog movement are supported in-game):

- **Left Stick / D-Pad:** Move / navigate menus
- **Right Stick / L1 / R1:** Rotate camera
- **A / B / X / Y / RB / Start:** Confirm / Cancel / Aim / Shoot / Reload / Interact / Inventory / Pause (matches on-screen Xbox prompts)
- **Select + Start:** Exit game (PortMaster `gptokeyb2` hotkey)

## Building

### Prerequisites (Linux x86_64 or arm64 host)

- `.NET 8 SDK` (`dotnet`)
- `Rust` (`cargo`), `gcc`, `g++`, `git`, `curl`, `python3`, `innoextract` (for GOG `.exe` installers)
- Either:
  - The prebuilt open-source ARM64 runtime archive from [Releases](https://github.com/ruslan-k/crow-country-portmaster/releases) (`Crow-Country-ARM64-Runtime-*.zip`, **recommended** — avoids a ~20 min Docker Mono build), **or**
  - Docker with `linux/arm64` binfmt support to compile `ua_host`, `libil2cpp_mono.so`, and Unity `2022.3` ARM64 Mono locally.

### Quick Build (with prebuilt open-source ARM64 runtime)

1. Download `Crow-Country-ARM64-Runtime-v1.0.0.zip` from [Releases](https://github.com/ruslan-k/crow-country-portmaster/releases) and extract it into `prebuilt/arm64/`:
   ```bash
   mkdir -p prebuilt/arm64
   unzip Crow-Country-ARM64-Runtime-v1.0.0.zip -d prebuilt/arm64
   ```
2. Run `./build.sh` pointing at your GOG installer `.exe` (or extracted *Crow Country* game folder):
   ```bash
   ./build.sh --game "/path/to/setup_crow_country_1.0.7_(64bit)_(82810).exe"
   ```
   `build.sh` automatically clones `portmaster-unity`, applies [`patches/portmaster-unity-gles3-fixes.patch`](patches/portmaster-unity-gles3-fixes.patch), downloads the official Unity `2022.3.49f1` Android ARM64 player directly from Unity's public CDN, converts shaders/textures/audio, patches assemblies and `catalog.json`, and packs the PortMaster package into `out/portmaster/`.

### Installing on Handheld (ROCKNIX / PortMaster)

Copy the generated files from `out/portmaster/` into your handheld's ports folder (e.g. `/storage/roms/ports/`):

```
/storage/roms/ports/
├── Crow Country.sh
└── crow-country/
    ├── crow-country.apk
    ├── Game_Data/
    ├── lib/
    ├── ua_host
    ├── port.env
    ├── gamepad.ini
    ├── port.json
    ├── data/
    └── Saves/
```

Saves are stored in `crow-country/data/` and `crow-country/Saves/`.

### Optional Tuning (`crow-country/port.env`)

- `UA_RENDER_SIZE=1920x1080` — force native 1080p UI/swapchain rendering (defaults to `1280x720` on `>720p` displays for locked 60 FPS).
- `UA_PRESENT_THREAD=0` / `UA_GL_REC=0` — disable threaded GLES3 replay / presentation if troubleshooting on a specific driver (enabled by default).
- `UA_FPS=1` — enable live frame-time / FPS logging in `crow-country/log.txt`.
- `UA_PAD_NAME` — controller name presented to Rewired (default: `"Xbox Wireless Controller"`).

## License

Build scripts, launcher templates, `port.json`, `CrowPatcher`, `CrowRuntime`, `patch_catalog.py`, and shader patches are licensed under the [MIT License](LICENSE). See [THIRD_PARTY_LICENSES.md](THIRD_PARTY_LICENSES.md) for upstream open-source runtime licenses.
