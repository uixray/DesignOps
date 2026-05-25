; ==============================================================================
; 🧠 MODULE: RUNTIME
; VERSION: 24.2 (Feat: Global Meta-Prompt)
; DESCRIPTION: Внедрена глобальная системная инструкция (Meta-Prompt) для всех запросов.
; ==============================================================================

if (A_LineFile == A_ScriptFullPath) {
    MsgBox("Error: Run 'DesignOps.ahk' instead of this file.", "DesignOps Error", 16)
    ExitApp
}

class AIWorkerManager {
    static PID := 0
    static Stdin := 0
    static Stdout := 0
    static Stderr := 0
    static ShellObj := 0
    static Exec := 0

    static Init() {
        if (this.PID && ProcessExist(this.PID))
            return

        this.ShellObj := ComObject("WScript.Shell")
        this.ShellObj.CurrentDirectory := A_ScriptDir
        WorkerScript := A_ScriptDir . "\Lib\AI_Runner.ahk"

        if !FileExist(WorkerScript) {
            MsgBox("Critical Error: 'Lib\AI_Runner.ahk' not found.", "DesignOps", 16)
            return
        }

        AhkRuntime := this.GetRuntimePath()
        if (AhkRuntime == "") {
            MsgBox("Critical Error: AutoHotkey v2 runtime not found for AI worker.", "DesignOps", 16)
            return
        }

        Cmd := '"' . AhkRuntime . '" /cp65001 "' . WorkerScript . '"'

        try {
            this.Exec := this.ShellObj.Exec(Cmd)
            this.PID := this.Exec.ProcessID
            this.Stdin := this.Exec.StdIn
            this.Stdout := this.Exec.StdOut
            this.Stderr := this.Exec.StdErr
        } catch as e {
            MsgBox("Failed to start AI Worker: " . e.Message)
        }
    }

    static GetRuntimePath() {
        if (!A_IsCompiled && A_AhkPath != "")
            return A_AhkPath

        Candidates := [
            "C:\Design Program\AutoHotkey\v2\AutoHotkey64.exe",
            "C:\Design Program\AutoHotkey\v2\AutoHotkey.exe",
            "C:\Program Files\AutoHotkey\v2\AutoHotkey64.exe",
            "C:\Program Files\AutoHotkey\v2\AutoHotkey.exe",
            "C:\Program Files\AutoHotkey\AutoHotkey64.exe",
            "C:\Program Files\AutoHotkey\AutoHotkey.exe"
        ]

        for Path in Candidates {
            if FileExist(Path)
                return Path
        }
        return ""
    }

    static SendRequest(ReqMap) {
        global JSON

        Loop 2 {
            this.Init()

            if (!this.Exec || this.Exec.Status == 1) {
                ErrLog := "Process died immediately."
                try ErrLog := this.Stderr.ReadAll()
                this.Terminate()

                if (A_Index == 1) {
                    Sleep 100
                    continue
                }
                return Map("text", "Error: Worker failed to start.`nLog: " . ErrLog)
            }

            try {
                JsonLine := JSON.Stringify(ReqMap, 0)
                JsonLine := this.EscapeUnicode(JsonLine) ; ASCII Protection

                this.Stdin.WriteLine(JsonLine)

                if (this.Stdout.AtEndOfStream) {
                    ErrLog := ""
                    try ErrLog := this.Stderr.ReadAll()
                    if (A_Index == 1) {
                        this.Terminate()
                        continue
                    }
                    return Map("text", "Error: Worker crashed.`nLog: " . ErrLog)
                }

                RawLine := this.Stdout.ReadLine()
                DecodedLine := this.FixEncoding(RawLine)

                return JSON.Parse(DecodedLine)

            } catch as e {
                this.Terminate()
                if (A_Index == 1)
                    continue
                return Map("text", "Worker Comm Error: " . e.Message)
            }
        }
    }

    static EscapeUnicode(Str) {
        Out := ""
        Loop Parse, Str {
            Code := Ord(A_LoopField)
            if (Code > 127)
                Out .= "\u" . Format("{:04X}", Code)
            else
                Out .= A_LoopField
        }
        return Out
    }

    static FixEncoding(Text) {
        try {
            Buf := Buffer(StrPut(Text, "CP1251"))
            StrPut(Text, Buf, "CP1251")
            return StrGet(Buf, "UTF-8")
        } catch {
            return Text
        }
    }

    static SanitizeText(Str) {
        if (Str == "")
            return ""
        Str := StrReplace(Str, "`v", " ")
        Str := StrReplace(Str, Chr(0), "")
        return Str
    }

    static Terminate() {
        if (this.PID) {
            if ProcessExist(this.PID)
                ProcessClose(this.PID)
            this.PID := 0
            this.Exec := 0
            this.Stdin := 0
            this.Stdout := 0
            this.Stderr := 0
        }
    }
}

; --- ХОТКЕИ И ЛОГИКА ---

RegisterAppHotkeys() {
    global AppList
    if IsSet(AppList) {
        for Name, Data in AppList {
            if (Data.Key != "") {
                try Hotkey(Data.Key, RunApp.Bind(Data.Path))
            }
        }
    }
    AIWorkerManager.Init()
}

RegisterActiveHotkeys() {
    global ScriptActive, Config

    HotIf (*) => ScriptActive
    try Hotkey(Config.Hotkeys.DeepLink, (*) => SmartOpenFigma())
    try Hotkey(Config.Hotkeys.AIMenu, (*) => ShowAIMenu())
    try Hotkey(Config.Hotkeys.Snippet, (*) => ShowSnippetMenu())
    try Hotkey(Config.Hotkeys.Case, (*) => ChangeSelectionCase())
    try Hotkey(Config.Hotkeys.Plugin, (*) => ShowPluginMenu())
    try Hotkey(Config.Hotkeys.Agent, (*) => ShowAgentMenu())
    try Hotkey(Config.Hotkeys.Skill, (*) => ShowSkillMenu())
    try Hotkey(Config.Hotkeys.BufferSave, (*) => SaveSelectionToPromptBuffer())
    try Hotkey(Config.Hotkeys.BufferMenu, (*) => ShowPromptBufferMenu())
    HotIf
}

GetContextSystemPrompt() {
    global Config
    for ExeName, Instruction in Config.ContextRules {
        if WinActive("ahk_exe " . ExeName) {
            return " [CONTEXT: " . Instruction . "]"
        }
    }
    return ""
}

ShowCustomPromptInput() {
    global Config

    InputUI := Gui("-Caption +AlwaysOnTop +ToolWindow +Owner", "Custom AI Prompt")
    InputUI.BackColor := "181818"
    SetDarkMode(InputUI)

    InputUI.SetFont("s11 cE0E0E0", "Segoe UI Semibold")
    InputUI.Add("Text", "x20 y15 w300 BackgroundTrans", "📝 Свой запрос к AI")

    InputUI.SetFont("s12 cWhite", "Segoe UI")
    EditBox := InputUI.Add("Edit", "x20 y+10 w560 h40 Background252525 -Border")

    InputUI.SetFont("s9 c808080", "Segoe UI")
    InputUI.Add("Text", "x20 y+10 w560 BackgroundTrans", "Нажмите [Enter] для отправки или [Esc] для отмены.")

    BtnHidden := InputUI.Add("Button", "x-100 y-100 w1 h1 +Default")

    EnableBlur(InputUI.Hwnd)

    SubmitAction(*) {
        PromptText := EditBox.Value
        InputUI.Destroy()
        if (PromptText != "")
            AskLocalAI(PromptText)
    }

    BtnHidden.OnEvent("Click", SubmitAction)
    InputUI.OnEvent("Escape", (*) => InputUI.Destroy())

    InputUI.Show("w600 h120 Center")
    EditBox.Focus()
}

AskLocalAI(CustomPrompt, OverrideProvider := "", Options := "") {
    global Config

    TargetWinID := WinExist("A")
    if (!TargetWinID) {
        Sleep 10
        TargetWinID := WinExist("A")
    }

    SaveClip := ClipboardAll()
    A_Clipboard := ""
    Send "^c"
    if !ClipWait(0.5) {
        ShowTooltip("⚠️ Выделите текст!")
        return
    }
    UserText := A_Clipboard

    ; UI (Progress)
    ProgressUI := Gui("-Caption +AlwaysOnTop +ToolWindow +Owner", "DesignOps AI")
    ProgressUI.BackColor := "181818"
    SetDarkMode(ProgressUI)

    ProgressUI.SetFont("s18", "Segoe UI Emoji")
    ProgressUI.Add("Text", "x20 y20 w40 h40 Center BackgroundTrans", "✨")

    ProgressUI.SetFont("s11 cE0E0E0", "Segoe UI Semibold")
    ProgressUI.Add("Text", "x+10 yp+5 w300 h30 BackgroundTrans vStatusText", "AI Thinking...")

    ActiveProvName := (OverrideProvider != "") ? OverrideProvider : Config.AI.ActiveProvider
    Profile := Config.GetProviderProfile(ActiveProvName)

    ModelName := Profile.Model
    if (StrLen(ModelName) > 20)
        ModelName := SubStr(ModelName, 1, 18) . "..."

    InfoStr := ActiveProvName . " (" . ModelName . ")"

    ProgressUI.SetFont("s9 c808080", "Segoe UI")
    ProgressUI.Add("Text", "x380 yp+2 w280 h30 Right BackgroundTrans", InfoStr)

    ProgressUI.Add("Progress", "x0 y+15 w700 h2 c007ACC Background333333", 100)

    ProgressUI.SetFont("s10 cAAAAAA", "Consolas")
    ResponseHeight := GetSafeAiWindowHeight() - 95
    TxtControl := ProgressUI.Add("Edit", "x20 y+15 w660 h" . ResponseHeight . " ReadOnly +Multi +VScroll -E0x200 Background252525 cAAAAAA vResponseText", "")

    EnableBlur(ProgressUI.Hwnd)
    WinWidth := 700
    WinHeight := GetSafeAiWindowHeight()
    PosY := GetSafeAiWindowY(WinHeight)
    ProgressUI.Show("w" . WinWidth . " h" . WinHeight . " xCenter y" . PosY . " Hide NoActivate")
    FadeIn(ProgressUI)

    FinalText := TryRequest(Profile, CustomPrompt, UserText, Options)

    if (SubStr(FinalText, 1, 5) == "Error" && OverrideProvider != "" && OverrideProvider != Config.AI.ActiveProvider) {
        ProgressUI["StatusText"].Text := "⚠️ Retry with Default..."
        DefaultProfile := Config.GetProviderProfile(Config.AI.ActiveProvider)
        FinalText := TryRequest(DefaultProfile, CustomPrompt, UserText, Options)
    }

    ProgressUI["StatusText"].Text := "⚡ Streaming..."
    CurrentStr := ""
    Loop Parse, FinalText {
        CurrentStr .= A_LoopField
        TxtControl.Value := CurrentStr
        Sleep (StrLen(FinalText) > 200 ? 1 : 5)
    }

    Sleep 400
    FadeOut(ProgressUI)
    ProgressUI.Destroy()

    if (FinalText != "" && SubStr(FinalText, 1, 5) != "Error") {
        A_Clipboard := FinalText
        if ClipWait(1) {
            if (TargetWinID && !WinActive("ahk_id " . TargetWinID)) {
                try {
                    WinActivate("ahk_id " . TargetWinID)
                    WinWaitActive("ahk_id " . TargetWinID, , 1)
                }
            }
            Send "^v"
            Sleep 600
            ShowTooltip("✨ Готово")
        }
    } else {
        MsgBox("AI Error: " . FinalText)
    }

    A_Clipboard := SaveClip
}

GetSafeAiWindowHeight() {
    MaxHeight := A_ScreenHeight - 180
    if (MaxHeight < 260)
        return 260
    if (MaxHeight > 560)
        return 560
    return MaxHeight
}

GetSafeAiWindowY(WinHeight) {
    PosY := A_ScreenHeight - WinHeight - 80
    if (PosY < 40)
        return 40
    return PosY
}

TryRequest(Profile, SystemPrompt, UserText, Options := "") {
    global Config, JSON
    IsYandex := (InStr(Profile.URL, "yandex") > 0 || InStr(Profile.Model, "gpt://") > 0)

    ContextHint := GetContextSystemPrompt()

    ShouldIgnoreContext := (IsObject(Options) && Options.HasOwnProp("ignore_context") && Options.ignore_context)

    LangInstruction := ""

    ; [META-PROMPT] Глобальная инструкция для всех запросов
    ; Она всегда вставляется в начало, чтобы задать "поведение робота".
    MetaInstructions := " [CRITICAL SYSTEM INSTRUCTION: You are a headless data processing tool, not a chatbot. 1. OUTPUT ONLY THE RAW RESULT. 2. NO conversational filler (e.g., 'Here is', 'Sure'). 3. NEVER wrap output in Markdown code blocks unless explicitly asked. 4. Do not translate code identifiers (variables/functions).] "

    if (ShouldIgnoreContext) {
        ; Если игнорируем контекст, добавляем еще более строгий приказ
        ContextHint := " [MODE: RAW TASK EXECUTION. IGNORE PREVIOUS CONTEXT RULES.]"
    } else {
        IsRussianContent := RegExMatch(SystemPrompt, "[а-яА-ЯёЁ]") || RegExMatch(UserText, "[а-яА-ЯёЁ]")
        if (IsRussianContent) {
            LangInstruction := " [OUTPUT LANGUAGE: Russian (Русский).]"
        } else {
            LangInstruction := " [OUTPUT LANGUAGE: Match the language of the user request.]"
        }
    }

    UserText := AIWorkerManager.SanitizeText(UserText)
    SystemPrompt := AIWorkerManager.SanitizeText(SystemPrompt)

    SafeTemp := Number(Profile.Temp)

    ; [INJECTION] Вставляем MetaInstructions перед основным промптом
    FullSysPrompt := MetaInstructions . SystemPrompt . ContextHint . LangInstruction

    if (IsYandex) {
        ; Yandex любит чистые инструкции в role: system
        BodyObj := Map(
            "modelUri", Profile.Model,
            "completionOptions", Map("stream", JSON.false, "temperature", SafeTemp, "maxTokens", 2000),
            "messages", [Map("role", "system", "text", FullSysPrompt), Map("role", "user", "text", UserText)]
        )
    } else {
        ; OpenAI/LM Studio
        BodyObj := Map(
            "model", Profile.Model,
            "messages", [Map("role", "system", "content", FullSysPrompt), Map("role", "user", "content", UserText)],
            "temperature", SafeTemp
        )
    }

    WorkerPayload := Map(
        "url", Profile.URL,
        "key", Profile.Key,
        "isYa", IsYandex ? 1 : 0,
        "payload", JSON.Stringify(BodyObj, 0)
    )

    ResponseObj := AIWorkerManager.SendRequest(WorkerPayload)
    return ResponseObj["text"]
}

SetDarkMode(GuiObj) {
    try {
        if (VerCompare(A_OSVersion, "10.0.17763") >= 0) {
            DllCall("dwmapi\DwmSetWindowAttribute", "Ptr", GuiObj.Hwnd, "Int", 20, "Int*", 1, "Int", 4)
        }
    }
}

EnableBlur(Hwnd) {
    try {
        DllCall("dwmapi\DwmSetWindowAttribute", "Ptr", Hwnd, "Int", 38, "Int*", 3, "Int", 4)
        DllCall("dwmapi\DwmSetWindowAttribute", "Ptr", Hwnd, "Int", 33, "Int*", 2, "Int", 4)
    }
}

FadeIn(GuiObj) {
    try {
        WinSetTransparent(0, GuiObj.Hwnd)
        GuiObj.Show("NoActivate")
        Loop 10 {
            WinSetTransparent(A_Index * 25, GuiObj.Hwnd)
            Sleep 10
        }
        WinSetTransparent("Off", GuiObj.Hwnd)
    }
}

FadeOut(GuiObj) {
    try {
        Loop 10 {
            WinSetTransparent(255 - (A_Index * 25), GuiObj.Hwnd)
            Sleep 10
        }
    }
}

ShowAIMenu() {
    global AppPrompts

    AIMenu := Menu()
    if (!IsSet(AppPrompts) || AppPrompts.Count = 0) {
        AIMenu.Add("⚠️ Нет промптов", (*) => ShowSettingsGui())
    } else {
        for Name, Data in AppPrompts {
            PromptText := (Type(Data) == "Object" || Type(Data) == "Map") ? Data.text : Data
            Provider := (Type(Data) == "Object" || Type(Data) == "Map") ? Data.provider : ""
            AIMenu.Add(Name, ApplyPrompt.Bind(PromptText, Provider, Data))
        }
    }

    AIMenu.Add()
    AIMenu.Add("📝 Другой запрос...", (*) => ShowCustomPromptInput())

    AIMenu.Show()
}

ApplyPrompt(SystemPrompt, Provider, Options, *) => AskLocalAI(SystemPrompt, Provider, Options)

ShowAgentMenu() {
    global AppAgents
    AMenu := Menu()
    AddPromptItems(AMenu, AppAgents)
    AMenu.Add()
    AMenu.Add("Prompt recipes", (*) => ShowRecipeMenu())
    AMenu.Add("Compose prompt...", (*) => ShowPromptComposer())
    AMenu.Show()
}

ShowSkillMenu() {
    global AppSkills
    SMenu := Menu()
    AddPromptItems(SMenu, AppSkills)
    SMenu.Add()
    SMenu.Add("Prompt recipes", (*) => ShowRecipeMenu())
    SMenu.Add("Compose prompt...", (*) => ShowPromptComposer())
    SMenu.Show()
}

AddPromptItems(TargetMenu, ItemsMap) {
    if (!IsSet(ItemsMap) || ItemsMap.Count = 0) {
        TargetMenu.Add("No items configured", (*) => ShowSettingsGui())
        return
    }
    for Name, Data in ItemsMap {
        Text := GetPromptText(Data)
        TargetMenu.Add(Name, PasteComposedPrompt.Bind(Text, true))
    }
}

GetPromptText(Data) {
    if (Type(Data) == "String")
        return Data
    if (Type(Data) == "Map" && Data.Has("text"))
        return Data["text"]
    if (Type(Data) == "Object" && HasProp(Data, "text"))
        return Data.text
    return ""
}

PasteComposedPrompt(Text, IncludeContext := true, *) {
    if (IncludeContext) {
        Ctx := GetContextSystemPrompt()
        if (Ctx != "")
            Text .= "`n`n" . Ctx
    }
    PasteSnippet(Text)
}

ShowRecipeMenu() {
    global PromptRecipes
    RMenu := Menu()
    if (!IsSet(PromptRecipes) || PromptRecipes.Count = 0) {
        RMenu.Add("No recipes configured", (*) => ShowSettingsGui())
    } else {
        for Name, Recipe in PromptRecipes {
            RMenu.Add(Name, PasteRecipe.Bind(Recipe))
        }
    }
    RMenu.Show()
}

PasteRecipe(Recipe, *) {
    PasteComposedPrompt(ComposeRecipe(Recipe), true)
}

ComposeRecipe(Recipe) {
    Parts := []
    if (Type(Recipe) == "String")
        return Recipe
    if (Type(Recipe) == "Map" && Recipe.Has("blocks")) {
        for _, Ref in Recipe["blocks"] {
            BlockText := ResolvePromptBlock(Ref)
            if (BlockText != "")
                Parts.Push(BlockText)
        }
        if (Recipe.Has("text") && Recipe["text"] != "")
            Parts.Push(Recipe["text"])
    }
    return JoinPromptParts(Parts)
}

ResolvePromptBlock(Ref) {
    global PromptBlocks
    DotPos := InStr(Ref, ".")
    if (!DotPos)
        return ""
    GroupName := SubStr(Ref, 1, DotPos - 1)
    ItemName := SubStr(Ref, DotPos + 1)
    if (!PromptBlocks.Has(GroupName))
        return ""
    Group := PromptBlocks[GroupName]
    if (Type(Group) != "Map" || !Group.Has(ItemName))
        return ""
    return GetPromptText(Group[ItemName])
}

JoinPromptParts(Parts) {
    Out := ""
    for _, Part in Parts {
        if (Part == "")
            continue
        if (Out != "")
            Out .= "`n`n"
        Out .= Part
    }
    return Out
}

ShowPromptComposer() {
    UI := Gui("-Caption +AlwaysOnTop +ToolWindow +Owner", "Prompt Composer")
    UI.BackColor := "181818"
    SetDarkMode(UI)
    UI.SetFont("s10 cE0E0E0", "Segoe UI")

    UI.Add("Text", "x24 y18 w430 BackgroundTrans", "Prompt Composer")
    RoleDDL := AddBlockDDL(UI, "roles", "x24 y+18 w390", "Role")
    TaskDDL := AddBlockDDL(UI, "tasks", "x24 y+16 w390", "Task")
    FormatDDL := AddBlockDDL(UI, "output_formats", "x24 y+16 w390", "Output format")
    ConstraintDDL := AddBlockDDL(UI, "constraints", "x24 y+16 w390", "Constraint")

    UI.Add("Text", "x24 y+16 w390 BackgroundTrans", "Model intelligence level:")
    IntelligenceDDL := UI.Add("DropDownList", "x24 y+5 w390 Choose2 Background252525 cE0E0E0", ["Fast", "Standard", "Advanced", "Expert"])

    UI.Add("Text", "x24 y+18 w390 BackgroundTrans", "Extra task/context:")
    Extra := UI.Add("Edit", "x24 y+6 w430 h165 Background252525 cE0E0E0 +Multi")

    UI.Add("Text", "x480 y18 w430 BackgroundTrans", "Preview")
    Preview := UI.Add("Edit", "x480 y+12 w430 h490 ReadOnly +Multi +VScroll -E0x200 Background252525 cAAAAAA")

    InsertBtn := UI.Add("Button", "x24 y+22 w140 h34 +Default", "Insert template")
    GenerateBtn := UI.Add("Button", "x+12 yp w170 h34", "Generate full prompt")
    UI.Add("Button", "x+12 yp w100 h34", "Cancel").OnEvent("Click", (*) => UI.Destroy())

    InsertBtn.OnEvent("Click", (*) => SubmitPromptComposer(UI, RoleDDL, TaskDDL, FormatDDL, ConstraintDDL, IntelligenceDDL, Extra))
    GenerateBtn.OnEvent("Click", (*) => GeneratePromptFromComposer(UI, RoleDDL, TaskDDL, FormatDDL, ConstraintDDL, IntelligenceDDL, Extra))
    WirePromptPreview(Preview, RoleDDL, TaskDDL, FormatDDL, ConstraintDDL, IntelligenceDDL, Extra)
    UI.OnEvent("Escape", (*) => UI.Destroy())
    EnableBlur(UI.Hwnd)
    UpdatePromptPreview(Preview, RoleDDL, TaskDDL, FormatDDL, ConstraintDDL, IntelligenceDDL, Extra)
    UI.Show("w940 h660 Center")
}

AddBlockDDL(UI, GroupName, Pos, Label) {
    global PromptBlocks
    UI.Add("Text", Pos . " BackgroundTrans", Label . ":")
    Items := ["(none)"]
    if (PromptBlocks.Has(GroupName)) {
        for K, _ in PromptBlocks[GroupName] {
            Items.Push(K)
        }
    }
    return UI.Add("DropDownList", "x24 y+5 w390 Choose1 Background252525 cE0E0E0", Items)
}

WirePromptPreview(Preview, RoleDDL, TaskDDL, FormatDDL, ConstraintDDL, IntelligenceDDL, Extra) {
    Handler := (*) => UpdatePromptPreview(Preview, RoleDDL, TaskDDL, FormatDDL, ConstraintDDL, IntelligenceDDL, Extra)
    RoleDDL.OnEvent("Change", Handler)
    TaskDDL.OnEvent("Change", Handler)
    FormatDDL.OnEvent("Change", Handler)
    ConstraintDDL.OnEvent("Change", Handler)
    IntelligenceDDL.OnEvent("Change", Handler)
    Extra.OnEvent("Change", Handler)
}

UpdatePromptPreview(Preview, RoleDDL, TaskDDL, FormatDDL, ConstraintDDL, IntelligenceDDL, Extra) {
    Preview.Value := BuildComposerPrompt(RoleDDL, TaskDDL, FormatDDL, ConstraintDDL, IntelligenceDDL, Extra)
}

BuildComposerPrompt(RoleDDL, TaskDDL, FormatDDL, ConstraintDDL, IntelligenceDDL, Extra) {
    Parts := []
    AddSelectedBlock(Parts, "roles", RoleDDL.Text)
    AddSelectedBlock(Parts, "tasks", TaskDDL.Text)
    AddSelectedBlock(Parts, "output_formats", FormatDDL.Text)
    AddSelectedBlock(Parts, "constraints", ConstraintDDL.Text)
    Parts.Push(GetIntelligenceInstruction(IntelligenceDDL.Text))
    if (Extra.Value != "")
        Parts.Push("### Task context`n" . Extra.Value)
    return JoinPromptParts(Parts)
}

SubmitPromptComposer(UI, RoleDDL, TaskDDL, FormatDDL, ConstraintDDL, IntelligenceDDL, Extra) {
    DraftPrompt := BuildComposerPrompt(RoleDDL, TaskDDL, FormatDDL, ConstraintDDL, IntelligenceDDL, Extra)
    UI.Destroy()
    PasteComposedPrompt(DraftPrompt, true)
}

GeneratePromptFromComposer(UI, RoleDDL, TaskDDL, FormatDDL, ConstraintDDL, IntelligenceDDL, Extra) {
    DraftPrompt := BuildComposerPrompt(RoleDDL, TaskDDL, FormatDDL, ConstraintDDL, IntelligenceDDL, Extra)
    IntelligenceLevel := IntelligenceDDL.Text
    UI.Destroy()
    GeneratedPrompt := GenerateFullPromptWithAI(DraftPrompt, IntelligenceLevel)
    if (GeneratedPrompt != "")
        PasteComposedPrompt(GeneratedPrompt, false)
}

GetIntelligenceInstruction(Level) {
    if (Level == "Fast")
        return "### Model intelligence level`nFast: use a lightweight model or shallow reasoning. Prefer short, direct instructions."
    if (Level == "Advanced")
        return "### Model intelligence level`nAdvanced: use a stronger model and deeper reasoning. Include constraints, edge cases, and verification criteria."
    if (Level == "Expert")
        return "### Model intelligence level`nExpert: use the strongest available model and maximum useful reasoning. Make implicit context explicit, resolve ambiguities, and produce a production-grade prompt."
    return "### Model intelligence level`nStandard: use balanced reasoning. Be specific, structured, and practical."
}

GenerateFullPromptWithAI(DraftPrompt, IntelligenceLevel) {
    global Config
    if (Trim(DraftPrompt) == "") {
        ShowTooltip("Prompt template is empty")
        return ""
    }

    Profile := Config.GetProviderProfile(Config.AI.ActiveProvider)
    SystemPrompt := "You are a senior prompt engineer. Turn the user's rough prompt template into a complete, reusable prompt for an AI assistant. Preserve the user's intent, role, task, constraints, target app context, output format, and model intelligence level. Make implicit requirements explicit. Return only the final prompt in Markdown. Do not add commentary."
    UserText := "Model intelligence level: " . IntelligenceLevel . "`n`nTemplate:`n" . DraftPrompt

    ShowTooltip("Generating prompt...")
    Result := TryRequest(Profile, SystemPrompt, UserText, { ignore_context: 1 })
    if (Result == "" || SubStr(Result, 1, 5) == "Error") {
        MsgBox("AI prompt generation failed:`n" . Result, "DesignOps", "Icon!")
        return ""
    }
    return Result
}

AddSelectedBlock(Parts, GroupName, ItemName) {
    if (ItemName == "" || ItemName == "(none)")
        return
    Text := ResolvePromptBlock(GroupName . "." . ItemName)
    if (Text != "")
        Parts.Push(Text)
}

ShowSnippetMenu() {
    global AppSnippets
    SMenu := Menu()
    if (!IsSet(AppSnippets) || AppSnippets.Count = 0) {
        SMenu.Add("⚠️ Нет сниппетов", (*) => ShowSettingsGui())
    } else {
        for Name, Text in AppSnippets {
            SMenu.Add(Name, PasteSnippet.Bind(Text))
        }
    }
    SMenu.Show()
}

SaveSelectionToPromptBuffer() {
    ClipSaved := ClipboardAll()
    A_Clipboard := ""
    Send "^c"
    if !ClipWait(0.7) {
        A_Clipboard := ClipSaved
        ShowTooltip("Select text to save")
        return
    }

    Text := Trim(A_Clipboard, " `t`r`n")
    A_Clipboard := ClipSaved

    if (Text == "") {
        ShowTooltip("Selection is empty")
        return
    }

    FileAppend(BuildPromptBufferItem(Text), GetPromptBufferPath(), "UTF-8")
    ShowTooltip("Saved to prompt buffer")
}

BuildPromptBufferItem(Text) {
    WinTitle := ""
    ExeName := ""
    try WinTitle := WinGetTitle("A")
    try ExeName := WinGetProcessName("A")
    Stamp := FormatTime(, "yyyy-MM-dd HH:mm:ss")

    return "`n---`n" .
        "date: " . Stamp . "`n" .
        "app: " . ExeName . "`n" .
        "window: " . WinTitle . "`n" .
        "---`n" .
        Text . "`n"
}

GetPromptBufferPath() {
    return A_ScriptDir . "\prompt-buffer.md"
}

ShowPromptBufferMenu() {
    BMenu := Menu()
    Items := ReadPromptBufferItems()

    if (Items.Length == 0) {
        BMenu.Add("Buffer is empty", (*) => "")
    } else {
        Loop Items.Length {
            Item := Items[A_Index]
            BMenu.Add(GetPromptBufferMenuTitle(Item, A_Index), PasteComposedPrompt.Bind(Item, false))
        }
        BMenu.Add()
        BMenu.Add("Insert all", (*) => PasteComposedPrompt(ReadPromptBufferText(), false))
        BMenu.Add("Open buffer file", (*) => Run(GetPromptBufferPath()))
        BMenu.Add("Clear buffer", (*) => ClearPromptBuffer())
    }

    BMenu.Show()
}

ReadPromptBufferText() {
    Path := GetPromptBufferPath()
    if !FileExist(Path)
        return ""
    try return FileRead(Path, "UTF-8")
    return ""
}

ReadPromptBufferItems() {
    Items := []
    Text := ReadPromptBufferText()
    if (Trim(Text) == "")
        return Items

    Parts := StrSplit(Text, "`n---`n")
    for _, Part in Parts {
        Clean := Trim(Part, " `t`r`n")
        if (Clean != "")
            Items.Push(Clean)
    }
    return Items
}

GetPromptBufferMenuTitle(Item, Index) {
    Lines := StrSplit(Item, "`n", "`r")
    Preview := ""
    for _, Line in Lines {
        L := Trim(Line)
        if (L == "" || L == "---" || InStr(L, "date:") == 1 || InStr(L, "app:") == 1 || InStr(L, "window:") == 1)
            continue
        Preview := L
        break
    }
    if (Preview == "")
        Preview := "Prompt " . Index
    if (StrLen(Preview) > 64)
        Preview := SubStr(Preview, 1, 61) . "..."
    return Index . ". " . Preview
}

ClearPromptBuffer() {
    if (MsgBox("Clear prompt buffer?", "DesignOps", "YesNo Icon!") != "Yes")
        return
    Path := GetPromptBufferPath()
    if FileExist(Path)
        FileDelete(Path)
    ShowTooltip("Prompt buffer cleared")
}

PasteSnippet(Text, *) {
    ClipSaved := ClipboardAll()
    A_Clipboard := Text
    Send "^v"
    Sleep 200
    A_Clipboard := ClipSaved
}

RunApp(Path, *) {
    try Run(Path)
}

ShowPluginMenu() {
    global AppPlugins
    FMenu := Menu()
    if IsSet(AppPlugins) {
        for Name, Data in AppPlugins {
            FMenu.Add(Name, RunPlugin.Bind(Data.Cmd, Data.Sub))
        }
    }
    FMenu.Show()
}

RunPlugin(Cmd, Sub, *) {
    global Config
    if !WinActive("ahk_exe Figma.exe") {
        ShowTooltip("⚠️ Figma не активна!")
        return
    }
    Send "^p"
    Sleep Config.Delays.FigmaOpen
    Send "{Text}" Cmd
    Sleep Config.Delays.FigmaSearch
    Send "{Enter}"
    if (Sub != "") {
        Sleep 1500
        Send "{Text}" Sub
        Sleep 300
        Send "{Enter}"
    }
}

SmartOpenFigma() {
    ClipSaved := ClipboardAll()
    A_Clipboard := ""
    Send "^c"
    if !ClipWait(0.5) {
        A_Clipboard := ClipSaved
        return
    }
    Url := A_Clipboard
    Url := Trim(Url, " `t`r`n")
    if InStr(Url, "figma.com") {
        Deep := RegExReplace(Url, "i).*?figma\.com\/(.*)", "figma://$1")
        try Run Deep
    }
    A_Clipboard := ClipSaved
}

ChangeSelectionCase() {
    ClipSaved := ClipboardAll()
    A_Clipboard := ""
    Send "^c"
    if !ClipWait(0.5) {
        return
    }
    T := A_Clipboard
    if (T == StrUpper(T)) {
        T := StrLower(T)
    } else if (T == StrLower(T)) {
        T := StrTitle(T)
    } else {
        T := StrUpper(T)
    }
    A_Clipboard := T
    Send "^v"
    Sleep 100
    A_Clipboard := ClipSaved
}

PlaySound(path, freq) {
    if FileExist(path) {
        SoundPlay(path)
    } else {
        SoundBeep(freq, 150)
    }
}

ShowTooltip(msg) {
    Tooltip(msg)
    SetTimer () => ToolTip(), -1000
}

OnExit(KillWorkerProcess)

KillWorkerProcess(ExitReason, ExitCode) {
    if (AIWorkerManager.PID) {
        if ProcessExist(AIWorkerManager.PID)
            ProcessClose(AIWorkerManager.PID)
    }
}
