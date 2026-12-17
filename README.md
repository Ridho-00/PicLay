# PicLay

Lightweight always-on-top Windows 11 image overlay app (C# WPF) with adjustable opacity, aspect-ratio-locked resizing, direct URL loading, and click-through Ghost Mode.

## Download

- **[Download PicLay.exe (Windows x64)](https://github.com/Ridho-00/PicLay/releases/latest/download/PicLay.exe)** *(Self-contained, no .NET runtime installation required)*

## Features

- **Always-on-Top & Adjustable Opacity** (`5%` – `100%`)
- **Click-Through / Ghost Mode** (`Ctrl+Shift+G` or **Ghost** button, plus a floating **Matikan Ghost** button at the top-right edge)
- **Aspect-Ratio-Locked Resizing** from any window edge or corner, plus exact `L × T` input, `Reset`, and `1:1`
- **Multiple Input Methods**: Open file (`Ctrl+O`), Drag & Drop, Paste from Clipboard (`Ctrl+V`), or Direct Image URL
- **Precision Controls**: Mouse wheel zoom, Arrow keys to nudge `1px` (`Shift + Arrow` for `10px`)
- **Windows 11 Fluent UI** with automatic Light/Dark theme support

## Build from Source

Requires [.NET SDK](https://dotnet.microsoft.com/download) (Windows):

```powershell
dotnet build ImageOverlayApp.csproj -c Release
```
