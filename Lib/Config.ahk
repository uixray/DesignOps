; ==============================================================================
; ⚙️ MODULE: CONFIG
; VERSION: 24.1 (Feat: Typography Prompt)
; DESCRIPTION: Добавлен промпт "Типограф" для обработки текста по стандартам.
; ==============================================================================
; ВАЖНО: Здесь НЕТ #Include "JSON.ahk", так как он уже подключен в главном файле.

class DesignConfig {
    IniFile := "settings.ini"
    JsonFile := "data.json"
    ProvidersList := []

    ; Дефолтные пути и ресурсы
    Paths := { Figma: "", Obsidian: "", Eagle: "", Telegram: "" }
    Assets := { IconOn: "Logo Color.ico", IconOff: "Logo Dark.ico", SoundOn: "SwitchOn.wav", SoundOff: "SwitchOff.wav" }
    System := { UseSounds: 1 }
    AI := { ActiveProvider: "LM Studio", URL: "", Model: "", Key: "", Temp: 0.7, Timeout: 45 }
    Delays := { FigmaOpen: 1000, FigmaSearch: 1200 }
    Hotkeys := { DeepLink: "#f", AIMenu: "F15", Snippet: "F16", Plugin: "!SC019", Case: "+!c", Agent: "F17", Skill: "F18", BufferSave: "F19", BufferMenu: "+F19" }

    ContextRules := Map()

    __New() {
    }

    InitDatabase() {
        if !FileExist(this.IniFile) {
            FileAppend("", this.IniFile, "UTF-8")
            this.CreateIniDefaults()
        }
        if !FileExist(this.JsonFile) {
            this.CreateJsonDefaults()
        }
        this.LoadDataToMemory()
        this.LoadSettings()
    }

    GetProviderProfile(ProviderName) {
        Section := "AI_" . ProviderName
        Profile := {}
        Profile.URL := this.Read(Section, "BaseURL", "")
        Profile.Model := this.Read(Section, "Model", "")
        RawKey := this.Read(Section, "API_Key", "")
        Profile.Key := this.Decrypt(RawKey)
        Profile.Temp := this.Read(Section, "Temperature", 0.7)
        Profile.Timeout := this.Read(Section, "Timeout", 45)
        return Profile
    }

    CreateProfile(NewName, SourceProfileName := "") {
        if (SourceProfileName != "") {
            Src := this.GetProviderProfile(SourceProfileName)
            this.WriteProfile(NewName, Src.URL, Src.Model, Src.Key, Src.Temp, Src.Timeout)
        } else {
            this.WriteProfile(NewName, "", "", "", "0.7", "45")
        }
        this.UpdateProvidersList()
    }

    DeleteProfile(Name) {
        try IniDelete(this.IniFile, "AI_" . Name)
        this.UpdateProvidersList()
    }

    UpdateProvidersList() {
        this.ProvidersList := []
        try {
            Sections := IniRead(this.IniFile)
            Loop Parse, Sections, "`n", "`r" {
                if (SubStr(A_LoopField, 1, 3) = "AI_") {
                    this.ProvidersList.Push(SubStr(A_LoopField, 4))
                }
            }
        }

        if (this.ProvidersList.Length == 0) {
            Defaults := ["LM Studio", "Ollama", "OpenAI", "DeepSeek", "Claude", "YandexGPT"]
            for P in Defaults
                this.WriteProfile(P, "", "", "", "0.7", "45")
            this.ProvidersList := Defaults
        }
    }

    CreateIniDefaults() {
        try {
            IniWrite("60", this.IniFile, "Main", "AI_Timeout_Sec")
            this.WriteProfile("LM Studio", "http://localhost:1234/v1/chat/completions", "hermes-3-llama-3.2-3b", "", "0.7", "45")
            IniWrite("LM Studio", this.IniFile, "AI_General", "ActiveProvider")
        } catch as e {
            MsgBox("Error creating INI defaults: " . e.Message)
        }
    }

    CreateJsonDefaults() {
        Data := Map()

        ; === БИБЛИОТЕКА ПРОМПТОВ (R-C-O) ===
        Prompts := Map()

        ; 1. Редактура (Context Aware: ON)
        Prompts["✨ Улучшить текст"] := Map("text", "Role: Professional Editor. Task: Rewrite the input text to be clearer, concise, and professional. Constraints: Preserve original meaning. No conversational filler. Output: Improved text only.", "provider", "", "ignore_context", 0)

        Prompts["📝 Исправить грамматику"] := Map("text", "Role: Proofreader. Task: Fix all grammar, spelling, and punctuation errors. Constraints: Do not change the style, only fix errors. Output: Corrected text only.", "provider", "", "ignore_context", 0)

        ; [NEW] Типограф
        Prompts["🖋️ Типограф (Лебедев)"] := Map("text", "Role: Senior Typographer. Task: Format the input text according to Russian typography standards. Rules: 1. Replace hyphens with em-dashes (—) surrounded by spaces. 2. Use chevrons («») for outer quotes and german quotes („“) for inner quotes. 3. Add non-breaking spaces after prepositions (1-3 chars) and before units (%, $, kg). 4. Remove double spaces. Constraints: Return ONLY the typographed text string.", "provider", "", "ignore_context", 1)

        ; 2. Перевод (Context Aware: OFF -> Чистый перевод)
        Prompts["🇺🇸 / 🇷🇺 Перевод"] := Map("text", "Role: Professional Translator. Task: Detect language. If Russian -> Translate to English (Business US). If English -> Translate to Russian (Literary). Constraints: Return ONLY the translation string. Do not add 'Here is the translation'.", "provider", "", "ignore_context", 1)

        ; 3. Код (Context Aware: OFF -> Чистый код)
        Prompts["🐍 Объяснить код"] := Map("text", "Role: Senior Tech Lead. Task: Explain this code snippet briefly. Constraints: Use Russian language. Use bullet points. Be concise.", "provider", "", "ignore_context", 0)

        ; [ВАЖНО] Запрет на Markdown и перевод переменных
        Prompts["🧹 Рефакторинг кода"] := Map("text", "Role: Senior Developer. Task: Refactor this code for performance and readability. Constraints: Return ONLY the raw code string. DO NOT use Markdown backticks (DO NOT translate code identifiers (variable names, function names, classes) - keep them in English.", "provider", "", "ignore_context", 1)
        Prompts["⚡ Оптимизировать CSS"] := Map("text", "Role: Frontend Dev. Task: Optimize this CSS/SCSS. Combine duplicates, use shorthand properties. Constraints: Return ONLY the raw CSS string. No Markdown.", "provider", "", "ignore_context", 1)

        Prompts["regex Генератор Regex"] := Map("text", "Role: Regex Expert. Task: Generate a Regular Expression for the described pattern. Constraints: Return ONLY the regex string. No explanations.", "provider", "", "ignore_context", 1)

        ; 4. Тон (Context Aware: ON)
        Prompts["📢 Tone: Official"] := Map("text", "Role: Corporate Communicator. Task: Rewrite text to be formal and official. Constraints: No filler words. Output: Text only.", "provider", "", "ignore_context", 0)

        Prompts["🤝 Tone: Friendly"] := Map("text", "Role: Community Manager. Task: Rewrite text to be friendly and approachable. Constraints: Use natural language. Output: Text only.", "provider", "", "ignore_context", 0)

        Prompts["⚠️ Tone: Ошибка (Error)"] := Map("text", "Role: UX Writer. Task: Rewrite this into a user-friendly error message. Constraints: Explain what happened and how to fix it. Avoid jargon. Output: Text only.", "provider", "", "ignore_context", 0)

        ; 5. Креатив и Данные (Context Aware: OFF)
        Prompts["💡 5 Идей заголовков"] := Map("text", "Role: Copywriter. Task: Generate 5 catchy headlines based on the input text. Constraints: Return a numbered list. No intro/outro text.", "provider", "", "ignore_context", 1)

        Prompts["🎨 Цветовая палитра"] := Map("text", "Role: UI Designer. Task: Suggest a color palette (5 colors) based on the mood of this text. Constraints: Return HEX codes and color names only. Format: Name: #HEX.", "provider", "", "ignore_context", 1)

        Prompts["🐟 Рыба-текст (Smart)"] := Map("text", "Role: Content Strategist. Task: Generate realistic placeholder text (dummy copy) based on the input topic. If input is empty or generic, generate business-neutral text in Russian. Constraints: NO Latin/Lorem Ipsum. Output: Text only.", "provider", "", "ignore_context", 1)

        Data["prompts"] := Prompts

        ; --- ПРАВИЛА КОНТЕКСТА ---
        Ctx := Map()
        Ctx["Code.exe"] := "Role: Developer. Constraints: Return RAW code. No markdown backticks."
        Ctx["Figma.exe"] := "Role: Senior UX Writer. Constraints: Be concise. No quotation marks. Use sentence case."
        Ctx["Obsidian.exe"] := "Role: Knowledge Manager. Constraints: Use valid Markdown syntax."

        ; Нейтральный контекст для Телеграм, чтобы не мешать переводу
        Ctx["Telegram.exe"] := "Environment: Chat. Constraints: Keep tone conversational."

        Ctx["chrome.exe"] := "Role: Assistant. Constraints: Be concise."
        Data["context_rules"] := Ctx

        Data["snippets"] := Map("📧 Sign", "С уважением,\nРэй\nProduct Designer", "Lorem", "Lorem ipsum dolor sit amet.")
        Data["plugins"] := Map("Unsplash", Map("cmd", "Unsplash", "sub", "Insert Random"))

        FPath := EnvGet("LOCALAPPDATA") . "\Figma\Figma.exe"
        Data["applications"] := Map("Figma", Map("path", FPath, "key", "F1"))

        try {
            JsonStr := JSON.Stringify(Data, 4)
            FileAppend(JsonStr, this.JsonFile, "UTF-8")
        } catch as e {
            MsgBox("Error creating JSON defaults: " . e.Message)
        }
    }

    WriteProfile(Name, Url, Model, Key, Temp, Timeout := "45") {
        Section := "AI_" . Name
        IniWrite(Url, this.IniFile, Section, "BaseURL")
        IniWrite(Model, this.IniFile, Section, "Model")
        EncKey := (Key != "") ? this.Encrypt(Key) : ""
        IniWrite(EncKey, this.IniFile, Section, "API_Key")
        IniWrite(Temp, this.IniFile, Section, "Temperature")
        IniWrite(Timeout, this.IniFile, Section, "Timeout")
    }

    LoadSettings() {
        this.UpdateProvidersList()

        this.System.UseSounds := this.Read("Main", "UseSounds", 1)
        this.AI.ActiveProvider := this.Read("AI_General", "ActiveProvider", "LM Studio")

        if (!HasValue(this.ProvidersList, this.AI.ActiveProvider) && this.ProvidersList.Length > 0)
            this.AI.ActiveProvider := this.ProvidersList[1]

        Profile := this.GetProviderProfile(this.AI.ActiveProvider)
        this.AI.URL := Profile.URL
        this.AI.Model := Profile.Model
        this.AI.Key := Profile.Key
        this.AI.Temp := Profile.Temp
        this.AI.Timeout := Profile.Timeout

        this.Delays.FigmaOpen := this.Read("Delays", "Figma_Open", 1000)
        this.Delays.FigmaSearch := this.Read("Delays", "Figma_Search", 1200)

        this.Hotkeys.DeepLink := this.Read("Hotkeys", "KeyDeepLink", "#f")
        this.Hotkeys.AIMenu := this.Read("Hotkeys", "KeyAIMenu", "F15")
        this.Hotkeys.Snippet := this.Read("Hotkeys", "KeySnippetMenu", "F16")
        this.Hotkeys.Plugin := this.Read("Hotkeys", "KeyPluginMenu", "!SC019")
        this.Hotkeys.Case := this.Read("Hotkeys", "KeyCaseSwitch", "+!c")
        this.Hotkeys.Agent := this.Read("Hotkeys", "KeyAgentMenu", "F17")
        this.Hotkeys.Skill := this.Read("Hotkeys", "KeySkillMenu", "F18")
        this.Hotkeys.BufferSave := this.Read("Hotkeys", "KeyPromptBufferSave", "F19")
        this.Hotkeys.BufferMenu := this.Read("Hotkeys", "KeyPromptBufferMenu", "+F19")
    }

    LoadDataToMemory() {
        global AppPrompts, AppSnippets, AppPlugins, AppList, AppAgents, AppSkills, PromptBlocks, PromptRecipes
        AppPrompts.Clear(), AppSnippets.Clear(), AppPlugins.Clear(), AppList.Clear()
        AppAgents.Clear(), AppSkills.Clear(), PromptBlocks.Clear(), PromptRecipes.Clear()
        this.ContextRules.Clear()

        try {
            if FileExist(this.JsonFile) {
                JsonText := FileRead(this.JsonFile, "UTF-8")

                if (JsonText == "") {
                    MsgBox("⚠️ Ошибка: Файл data.json пуст!", "Config Error", 16)
                    return
                }

                try {
                    Data := JSON.Parse(JsonText)
                } catch as e {
                    MsgBox("⚠️ Ошибка парсинга data.json: " . e.Message . "`n`nПроверьте синтаксис файла.", "Config Error", 16)
                    return
                }

                if Data.Has("prompts") {
                    for K, V in Data["prompts"] {
                        if (Type(V) == "String") {
                            AppPrompts[K] := { text: V, provider: "", ignore_context: 0 }
                        } else {
                            Prov := V.Has("provider") ? V["provider"] : ""
                            Txt := V.Has("text") ? V["text"] : ""
                            Ign := V.Has("ignore_context") ? V["ignore_context"] : 0
                            AppPrompts[K] := { text: Txt, provider: Prov, ignore_context: Ign }
                        }
                    }
                }
                if Data.Has("snippets") {
                    for K, V in Data["snippets"] {
                        AppSnippets[K] := V
                    }
                }
                if Data.Has("agents") {
                    for K, V in Data["agents"] {
                        AppAgents[K] := V
                    }
                }
                if Data.Has("skills") {
                    for K, V in Data["skills"] {
                        AppSkills[K] := V
                    }
                }
                if Data.Has("prompt_blocks") {
                    for K, V in Data["prompt_blocks"] {
                        PromptBlocks[K] := V
                    }
                }
                if Data.Has("recipes") {
                    for K, V in Data["recipes"] {
                        PromptRecipes[K] := V
                    }
                }
                if Data.Has("context_rules") {
                    for K, V in Data["context_rules"] {
                        this.ContextRules[K] := V
                    }
                }
                if Data.Has("plugins") {
                    for K, V in Data["plugins"] {
                        Cmd := V.Has("cmd") ? V["cmd"] : ""
                        Sub := V.Has("sub") ? V["sub"] : ""
                        AppPlugins[K] := { Cmd: Cmd, Sub: Sub }
                    }
                }
                if Data.Has("applications") {
                    for K, V in Data["applications"] {
                        Path := V.Has("path") ? V["path"] : ""
                        Key := V.Has("key") ? V["key"] : ""
                        AppList[K] := { Path: Path, Key: Key }
                    }
                }
            }
        } catch as e {
            MsgBox("Critical Config Load Error: " . e.Message)
        }
    }

    SaveJsonData() {
        global AppPrompts, AppSnippets, AppPlugins, AppList, AppAgents, AppSkills, PromptBlocks, PromptRecipes
        Data := Map()

        PMap := Map()
        for K, V in AppPrompts {
            Ign := (HasProp(V, "ignore_context") && V.ignore_context) ? 1 : 0
            PMap[K] := Map("text", V.text, "provider", V.provider, "ignore_context", Ign)
        }
        Data["prompts"] := PMap
        Data["snippets"] := AppSnippets
        Data["agents"] := AppAgents
        Data["skills"] := AppSkills
        Data["prompt_blocks"] := PromptBlocks
        Data["recipes"] := PromptRecipes
        Data["context_rules"] := this.ContextRules

        Plugs := Map()
        for K, V in AppPlugins {
            Plugs[K] := Map("cmd", V.Cmd, "sub", V.Sub)
        }
        Data["plugins"] := Plugs

        Apps := Map()
        for K, V in AppList {
            Apps[K] := Map("path", V.Path, "key", V.Key)
        }
        Data["applications"] := Apps

        try {
            JsonStr := JSON.Stringify(Data, 4)
            TempFile := this.JsonFile . ".tmp"
            if FileExist(TempFile)
                FileDelete(TempFile)
            FileAppend(JsonStr, TempFile, "UTF-8")

            if FileExist(this.JsonFile)
                FileMove(this.JsonFile, this.JsonFile . ".bak", 1)

            FileMove(TempFile, this.JsonFile, 1)
        } catch as e {
            MsgBox("Ошибка сохранения JSON: " . e.Message)
        }
    }

    Read(Sec, Key, Default) {
        try {
            val := IniRead(this.IniFile, Sec, Key)
            return (val != "") ? val : Default
        } catch {
            return Default
        }
    }

    Encrypt(Str) {
        if (Str == "")
            return ""
        Secret := 165
        Result := ""
        Loop Parse, Str {
            Hex := Format("{:02X}", Ord(A_LoopField) ^ Secret)
            Result .= Hex
        }
        return Result
    }

    Decrypt(HexStr) {
        if (HexStr == "")
            return ""
        if (Mod(StrLen(HexStr), 2) != 0 || !RegExMatch(HexStr, "^[0-9A-Fa-f]+$"))
            return HexStr
        Secret := 165
        Result := ""
        try {
            Loop StrLen(HexStr) / 2 {
                HexChar := SubStr(HexStr, (A_Index - 1) * 2 + 1, 2)
                Result .= Chr(Integer("0x" . HexChar) ^ Secret)
            }
        } catch {
            return HexStr
        }
        return Result
    }
}

HasValue(Haystack, Needle) {
    for index, value in Haystack {
        if (value = Needle)
            return true
    }
    return false
}
