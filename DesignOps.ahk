/*
    PROJECT: DesignOps Assistant
    VERSION: 21.1 (Hotfix: Function Conflict)
    DESCRIPTION: Главный файл. Исправлено дублирование функции TrayExitApp.
*/

#Requires AutoHotkey v2.0
#SingleInstance Force
FileEncoding "UTF-8"

; === ЗАВИСИМОСТИ ===
; Подключаем JSON здесь для использования в GUI и Config
#Include "Lib\JSON.ahk"

global AppPrompts := Map()
global AppSnippets := Map()
global AppPlugins := Map()
global AppList := Map()
global AppAgents := Map()
global AppSkills := Map()
global PromptBlocks := Map()
global PromptRecipes := Map()

global ScriptActive := true
global GuiDirty := false

; Подключаем модули
#Include "Lib\Config.ahk"
global Config := DesignConfig()
Config.InitDatabase()

#Include "Lib\Runtime.ahk"
#Include "Lib\GUI.ahk"

; --- TRAY MENU ---
A_TrayMenu.Delete()
A_TrayMenu.Add("AI Prompts", TrayOpenAIPrompts)
A_TrayMenu.Add("Agents", TrayOpenAgents)
A_TrayMenu.Add("Skills", TrayOpenSkills)
A_TrayMenu.Add("Prompt Composer", TrayOpenComposer)
A_TrayMenu.Add("Prompt Buffer", TrayOpenPromptBuffer)
A_TrayMenu.Add("⚙️ Настройки", TrayOpenSettings)
A_TrayMenu.Add("🔄 Перезагрузить", TrayReloadApp)
A_TrayMenu.Add("❌ Выход", TrayExitApp)

TrayOpenSettings(*) {
    ShowSettingsGui()
}

TrayOpenAIPrompts(*) {
    ShowAIMenu()
}

TrayOpenAgents(*) {
    ShowAgentMenu()
}

TrayOpenSkills(*) {
    ShowSkillMenu()
}

TrayOpenComposer(*) {
    ShowPromptComposer()
}

TrayOpenPromptBuffer(*) {
    ShowPromptBufferMenu()
}

TrayReloadApp(*) {
    ; Важно: Завершаем воркер перед перезагрузкой, чтобы не оставлять зомби-процессы
    try AIWorkerManager.Terminate()
    Reload()
}

TrayExitApp(*) {
    ; Исправлено: Единая функция выхода
    try AIWorkerManager.Terminate()
    ExitApp()
}

if FileExist(Config.Assets.IconOn)
    TraySetIcon(Config.Assets.IconOn)

; --- BOOTSTRAP ---
RegisterAppHotkeys()
RegisterActiveHotkeys()

; --- CONTROLLER ---
CapsLock:: {
    global ScriptActive := !ScriptActive
    if (ScriptActive) {
        if FileExist(Config.Assets.IconOn)
            TraySetIcon(Config.Assets.IconOn)
        if (Config.System.UseSounds)
            PlaySound(Config.Assets.SoundOn, 1000)
        ShowTooltip("🚀 Design Mode: ON")
    } else {
        if FileExist(Config.Assets.IconOff)
            TraySetIcon(Config.Assets.IconOff)
        if (Config.System.UseSounds)
            PlaySound(Config.Assets.SoundOff, 500)
        ShowTooltip("💤 Design Mode: OFF")
    }
}

; --- TYPOGRAPHY ---
#HotIf ScriptActive
!-:: Send "{U+2014}"
!SC00C:: Send "{U+2014}"
!+-:: Send "{U+2212}"
!.:: Send "{U+2026}"
!SC034:: Send "{U+2026}"
!Space:: Send "{U+00A0}"
^!Space:: Send "{U+2009}"
!x:: Send "{U+00D7}"
!SC02D:: Send "{U+00D7}"
!r:: Send "{U+20BD}"
!SC013:: Send "{U+20BD}"
!SC01A:: Send "{U+00AB}"
!SC01B:: Send "{U+00BB}"
!SC028:: Send "{U+0301}"
#HotIf

; --- CLEANUP ---
OnExit(AppExit)

AppExit(ExitReason, ExitCode) {
    try AIWorkerManager.Terminate()
    if FileExist("data.json.tmp")
        try FileDelete("data.json.tmp")
}
