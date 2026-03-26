<p align="center">
  <img src="docs/images/NightTray.png" style="width: 100px;" />
</p>

<h1 align="center">NightTray</h1>

**NightTray** is portable single-file Windows system tray utility for controlling Windows Night Light.

Built with C# / .NET 10, WinUI 3 (Windows App SDK 1.8), and [H.NotifyIcon.WinUI](https://github.com/HavenDV/H.NotifyIcon) for tray integration.

## Disclaimer

> This software modifies Windows registry values to control Night Light. While it only writes to user-level Night Light registry keys, incorrect or unexpected modifications to the Windows registry can cause system instability or other issues. Use this software at your own risk. The author is not responsible for any damage or data loss resulting from its use.

## Known Issues

- **Intensity slider not working after boot**: After a fresh Windows startup, the intensity slider may have no effect until you move the slider in **Windows Settings > Display > Night light** once.

## Features

- **System tray icon** — dynamic moon/sun icon reflecting Night Light state, adapts to taskbar theme
- **Left-click** — opens a popup overlay with a toggle and intensity slider
- **Ctrl+click** — instantly toggles Night Light on/off
- **Right-click** — context menu with layout, theme, and settings options
- **Auto-start** — optional launch at Windows startup
- **Portable** — single-file self-contained executable, no installation required

## Screenshots

### Demo
![demo](docs/screenshots/demo.gif)

### Images
<p align="center">
  <img src="docs/screenshots/horizontal-non-transparent.png" width="400" alt="Horizontal popup">
  &nbsp;&nbsp;
  <img src="docs/screenshots/horizontal-transparent.png" width="400" alt="Horizontal popup — transparent">
</p>

<p align="center">
  <img src="docs/screenshots/horizontal-light.png" width="400" alt="Horizontal popup — light theme">
</p>

<p align="center">
  <img src="docs/screenshots/vertical-transparent.png" width="120" alt="Vertical popup — transparent">
  &nbsp;&nbsp;
  <img src="docs/screenshots/context-menu.png" width="320" alt="Context menu">
</p>

## Installation

1. Download `NightTray.exe` from the [Releases](../../releases) page
2. Place it anywhere on your system (e.g., `%AppData%\NightTray\` or `C:\Tools\NightTray\`)
3. Run `NightTray.exe` it will appear in the system tray (very first start is a bit slow be patient)
4. (Optional) Right-click the tray icon and enable **Start with Windows** to launch automatically at login

No installer needed. To uninstall, close NightTray, disable auto-start if enabled, and delete the executable. Settings are stored in `%AppData%\NightTray\`.

## Compatibility

| Windows Version | Status |
|-----------------|--------|
| Windows 11 25H2 | Tested, works besides intensity after boot |
| Windows 11 (older builds) | Not tested |
| Windows 10 | Not tested |

## Build

Requires .NET 10 SDK. Targets `win-x64` only.

```bash
# Debug build
dotnet build src/NightTray

# Run
dotnet run --project src/NightTray

# Publish as single-file portable executable
dotnet publish src/NightTray -c Release -r win-x64 -o publish
```

Output: `publish/NightTray.exe`

## Troubleshooting

### Resetting Night Light registry keys

If Night Light gets into a broken state (e.g., toggle doesn't respond, intensity stuck, or settings appear corrupted), you can reset the registry blobs that Windows uses to store Night Light state.

1. Close NightTray
2. Open Registry Editor (`regedit`)
3. Navigate to:
   ```
   HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current
   ```
4. Delete the following two subkeys:
   - `default$windows.data.bluelightreduction.bluelightreductionstate`
   - `default$windows.data.bluelightreduction.settings`
5. Restart your computer
6. Open **Settings > Display > Night light** and configure your preferred schedule and intensity, Windows will recreate the registry keys with fresh values

## Credits

Night Light toggle and intensity logic ported from [TinyScreen](https://github.com/Maclay74/tiny-screen) by Maclay74 (Mikhail Kozlov), MIT License.

## License

MIT License - see [LICENSE](LICENSE) for details.

## Acknowledgements

This project was built entirely with AI-assisted development.
