# DesignOps Development Notes

DesignOps is a Windows AutoHotkey v2 project.

## Current Scope

The active product is the AutoHotkey version in the repository root. Older experiments such as Tauri/Svelte and Figma lint prototypes are not part of the active app.

## Important Files

- `DesignOps.ahk` - main entry point and tray menu.
- `Lib/Runtime.ahk` - hotkeys, menus, prompt composer, prompt buffer, AI orchestration.
- `Lib/Config.ahk` - INI/JSON config load/save.
- `Lib/GUI.ahk` - settings window.
- `Lib/AI_Runner.ahk` - isolated AI worker process.
- `data.json` - prompt/content database.
- `settings.example.ini` - public-safe local settings template.

## Rules

- Use AutoHotkey v2 syntax only.
- Do not commit `settings.ini`; it can contain API keys.
- Do not commit compiled EXE files or logs.
- Keep user-facing docs in UTF-8.
- Validate before release:

```powershell
& "C:\Design Program\AutoHotkey\v2\AutoHotkey64.exe" /ErrorStdOut /Validate ".\DesignOps.ahk"
```

## Build

```powershell
& "C:\Design Program\AutoHotkey\Compiler\Ahk2Exe.exe" `
  /in ".\DesignOps.ahk" `
  /out ".\DesignOps.exe" `
  /base "C:\Design Program\AutoHotkey\v2\AutoHotkey64.exe" `
  /icon ".\Logo Color.ico" `
  /mpress 0
```
