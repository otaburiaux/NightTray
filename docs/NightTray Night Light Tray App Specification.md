# NightTray - Night Light Tray App Specification

**Portable single-file EXE** system tray utility for Windows 11.

## Core Functionality

- **System Tray Icon**: Dynamic moon/sun icon reflecting Night Light state, adapts color to taskbar theme (white on dark, black on light)
- **Left Click**: Opens popup overlay centered on tray icon position
- **Ctrl+Click**: Instantly toggles Night Light on/off without opening popup
- **Right Click**: Context menu with layout, theme, and settings options

## Popup UI (Primary Interaction)

**Horizontal Layout** (default):

```
[Moon/Sun Toggle]  [---Slider: Intensity 0-100%---]  [Gear: Opens Settings]
```

**Vertical Layout**:

```
[Gear: Opens Settings]
[Slider: Intensity 0-100%]
[Moon/Sun Toggle]
```

### Popup Behavior

- **Auto-hide**: 3-second timer after show if mouse never enters; 3-second timer after mouse exits
- **Toggle on re-click**: Clicking tray icon while popup is visible hides it
- **Animations**: Fade in + scale up on show; fade out + scale down on hide
- **Always on top**: Window always appears on top of other
- **Transparent background**: Window with transparent background
- **Pill-shaped controls**: Each control wrapped in a `Border` with rounded corners, semi-opaque fill, and subtle border stroke. Theme-adaptive colors (dark fill on dark mode, light fill on light mode)
- **Transparent style option**: User can toggle pill backgrounds off, leaving just bare controls floating. Uses tighter spacing and smaller window sizes

### Popup Sizing

| Layout | Normal | Transparent |
|--------|--------|-------------|
| Horizontal | 270x52 | 240x52 |
| Vertical | 52x220 | 52x200 |

## Context Menu (Right Click)

```
- Switch Layout (Horizontal <-> Vertical)
- Transparent Style (toggle)
- Auto-Start with Windows (toggle)
---
- Open Night Light Settings
---
- Exit
```

## Technical Stack

- **Language**: C# / .NET 10
- **UI Framework**: WinUI 3 (Windows App SDK 1.8)
- **Tray Icon**: H.NotifyIcon.WinUI 2.4.1
- **Night Light Backend**: Registry manipulation based on TinyScreen NightLight.cs (MIT license - must retain attribution header)
  - Link: https://github.com/Maclay74/tiny-screen/blob/eb829186159309f01b31fe6d4d5201b5e63e07bd/TinyScreen/Src/Services/NightLight.cs

## Architecture & Key Lessons

### Single-file publish
Native AOT (`PublishAot`) is incompatible with WinUI 3 in practice. Use instead:
```xml
<PublishSingleFile>true</PublishSingleFile>
<SelfContained>true</SelfContained>
<PublishTrimmed>true</PublishTrimmed>
<TrimMode>full</TrimMode>
<IncludeAllContentForSelfExtract>true</IncludeAllContentForSelfExtract>
<WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>
<EnableMsixTooling>true</EnableMsixTooling>
```

**Required in Program.cs** (before anything else):
```csharp
Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", AppContext.BaseDirectory);
```

**Size optimization**: Remove unused native DLLs via MSBuild target `AfterTargets="ComputeResolvedFilesToPublishList"`:
- Safe to remove: DirectML, onnxruntime, WebView2, Widgets, NpuDetect, DiaSymReader
- Do NOT remove: WinUIEdit (needed for XAML rendering), locale folders (may cause issues)
- Result: ~76MB single exe (down from ~211MB)

### Persistence
- **Settings**: `%AppData%\NightTray\settings.json` with AOT-safe `JsonSerializerContext` source gen
- **Auto-start**: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` registry key
- **Settings model**: `PopupLayout` (Horizontal/Vertical), `PopupTheme` (Auto/Transparent)

### Single instance
Enforced via named `Mutex("NightTray_SingleInstance")` in `Program.cs`.

## Build Commands

```bash
# Build (debug)
dotnet build NightTray

# Run
dotnet run --project NightTray

# Publish as single-file portable executable
dotnet publish NightTray -c Release -r win-x64
```

## Deliverable

Single `NightTray.exe` (~76MB) - download, run, pin to tray. No installation required. Self-extracts dependencies on first launch.

