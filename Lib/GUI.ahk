; ==============================================================================
; 🎨 MODULE: GUI (CLASS-BASED)
; VERSION: 24.0 (Fix: Empty Menu Handler)
; DESCRIPTION: Добавлена защита от пустого меню и кнопка аварийного сброса.
; ==============================================================================

ShowSettingsGui() {
    Config.LoadDataToMemory()
    SettingsWindow(Config).Show()
}

class SettingsWindow {
    static Layout := {
        Width: 760,
        Height: 740,
        HeaderH: 45,
        Pad: 20,
        ContentW: 720,
        InputW: 600,
        LabelW: 340,
        BtnH: 35
    }

    UI := ""
    Cfg := ""
    IsDirty := false
    LastSelectedProvider := ""

    __New(configObj) {
        this.Cfg := configObj
        this.LastSelectedProvider := this.Cfg.AI.ActiveProvider
    }

    Show() {
        global AppPrompts, AppSnippets, AppPlugins, AppList, AppAgents, AppSkills
        L := SettingsWindow.Layout

        this.UI := Gui("-Caption +Border +ToolWindow +Owner", "DesignOps Settings")
        this.SetDarkTheme()

        this.UI.BackColor := "1E1E1E"
        this.UI.SetFont("s10 cE0E0E0", "Segoe UI")
        this.DarkIn := "Background252525"

        this.UI.OnEvent("Escape", (*) => this.ConfirmClose())

        HeaderBG := this.UI.Add("Text", Format("x0 y0 w{1} h{2} Background1A1A1A", L.Width, L.HeaderH), "")
        HeaderBG.OnEvent("Click", (*) => PostMessage(0xA1, 2, , this.UI.Hwnd))

        this.UI.SetFont("s11 w600", "Segoe UI")
        Title := this.UI.Add("Text", Format("x{1} y0 w500 h{2} 0x200 BackgroundTrans", L.Pad, L.HeaderH), "⚙️ DesignOps Settings")
        Title.OnEvent("Click", (*) => PostMessage(0xA1, 2, , this.UI.Hwnd))

        this.UI.SetFont("s10 w400", "Segoe UI")
        TabY := L.HeaderH + 10
        Tabs := this.UI.Add("Tab3", Format("x{1} y{2} w{3} h600", L.Pad / 2, TabY, L.Width - L.Pad), ["System", "AI", "Agents", "Skills", "Context", "Snips", "Plugins", "Apps", "Hotkeys", "Help"])

        ; === TAB 1: SYSTEM ===
        Tabs.UseTab(1)
        GroupW := L.Width - (L.Pad * 2) - 10

        this.UI.Add("GroupBox", Format("x{1} y+20 w{2} h80 Section cE0E0E0", L.Pad, GroupW), "General")
        this.UI.Add("Checkbox", "xs+20 ys+35 vCbSound cE0E0E0 Checked" . this.Cfg.System.UseSounds, " Включить звуковые эффекты").OnEvent("Click", (*) => this.MakeDirty())

        this.UI.Add("GroupBox", Format("x{1} y+30 w{2} h320 Section cE0E0E0", L.Pad, GroupW), "AI Profiles Manager")
        this.UI.Add("Text", "xs+20 ys+35 cE0E0E0", "Active Profile:")

        DDL := this.UI.Add("DropDownList", "x+15 yp-3 w200 vProvChoice Choose1 " . this.DarkIn, this.Cfg.ProvidersList)
        this.UI.Add("Button", "x+5 yp w30 h26", "+").OnEvent("Click", (*) => this.CreateNewProfile(DDL))
        this.UI.Add("Button", "x+5 yp w30 h26", "-").OnEvent("Click", (*) => this.DeleteCurrentProfile(DDL))

        try {
            DDL.Text := this.Cfg.AI.ActiveProvider
        } catch {
            if (this.Cfg.ProvidersList.Length > 0) {
                DDL.Choose(1)
            }
        }
        DDL.OnEvent("Change", (*) => this.SwitchProvider(DDL.Text))

        this.UI.Add("Text", "xs+20 y+20 cE0E0E0", "API Endpoint (URL):")
        this.UI.Add("Edit", Format("xs+20 y+5 w{1} vEditUrl {2} cE0E0E0", L.InputW, this.DarkIn), this.Cfg.AI.URL).OnEvent("Change", (*) => this.MakeDirty())

        this.UI.Add("Text", "xs+20 y+15 cE0E0E0", "API Key / Token (Encrypted):")
        this.UI.Add("Edit", Format("xs+20 y+5 w{1} vEditKey Password {2} cE0E0E0", L.InputW - 100, this.DarkIn), this.Cfg.AI.Key).OnEvent("Change", (*) => this.MakeDirty())

        this.UI.Add("Button", "x+10 yp-1 w90 h28", "Проверить").OnEvent("Click", (*) => this.TestConnection())

        this.UI.Add("Text", "xs+20 y+15 cE0E0E0", "Model Name / URI:")
        this.UI.Add("Edit", Format("xs+20 y+5 w350 vEditModel {1} cE0E0E0", this.DarkIn), this.Cfg.AI.Model).OnEvent("Change", (*) => this.MakeDirty())

        this.UI.Add("Text", "x+20 yp-22 cE0E0E0", "Temperature:")
        this.UI.Add("Edit", "xp y+5 w100 vEditTemp Number " . this.DarkIn . " cE0E0E0", this.Cfg.AI.Temp).OnEvent("Change", (*) => this.MakeDirty())

        this.UI.Add("Text", "x+20 yp-22 cE0E0E0", "Timeout (sec):")
        this.UI.Add("Edit", "xp y+5 w80 vEditTime Number " . this.DarkIn . " cE0E0E0", this.Cfg.AI.Timeout).OnEvent("Change", (*) => this.MakeDirty())

        this.UI.Add("Text", Format("xs+20 y+25 w{1} vProvHint cGray", L.InputW), "Управляйте профилями: [+] Добавить копию, [-] Удалить текущий.")

        ; === BUILDERS ===
        Tabs.UseTab(2)
        this.BuildEditor("AI Prompts", AppPrompts, "Prompt")
        Tabs.UseTab(3)
        this.BuildEditor("Agent Prompts", AppAgents, "Agent")
        Tabs.UseTab(4)
        this.BuildEditor("Skill Prompts", AppSkills, "Skill")
        Tabs.UseTab(5)
        this.BuildEditor("Context Rules", this.Cfg.ContextRules, "Ctx")
        Tabs.UseTab(6)
        this.BuildEditor("Text Snippets", AppSnippets, "Snip")
        Tabs.UseTab(7)
        this.BuildPluginEditor()
        Tabs.UseTab(8)
        this.BuildAppEditor()

        ; === TAB 9: HOTKEYS ===
        Tabs.UseTab(9)
        this.UI.Add("GroupBox", Format("x{1} y+20 w{2} h360 Section cE0E0E0", L.Pad, GroupW), "Hotkeys Configuration")
        this.AddVisualHotkey("AI Menu (F15):", this.Cfg.Hotkeys.AIMenu, "HKAIMenu", "xs+20 ys+40")
        this.AddVisualHotkey("Snippets (F16):", this.Cfg.Hotkeys.Snippet, "HKSnip", "y+25")
        this.AddVisualHotkey("Agents (F17):", this.Cfg.Hotkeys.Agent, "HKAgent", "y+25")
        this.AddVisualHotkey("Skills (F18):", this.Cfg.Hotkeys.Skill, "HKSkill", "y+25")
        this.AddVisualHotkey("Save Buffer (F19):", this.Cfg.Hotkeys.BufferSave, "HKBufferSave", "y+25")
        this.AddVisualHotkey("Buffer Menu (Shift+F19):", this.Cfg.Hotkeys.BufferMenu, "HKBufferMenu", "y+25")
        this.AddVisualHotkey("Change Case (Shift+Alt+C):", this.Cfg.Hotkeys.Case, "HKCase", "y+25")

        this.UI.Add("Text", "x+180 y" . (TabY + 65) . " cE0E0E0", "Plugins (Alt+P):")
        this.UI.Add("Hotkey", "y+5 w150 vHKPlug", this.KeyToHuman(this.Cfg.Hotkeys.Plugin)).OnEvent("Change", (*) => this.MakeDirty())

        this.UI.Add("Text", "xp y+25 cE0E0E0", "Deep Link (#f):")
        this.UI.Add("Edit", "y+5 w140 vHKDeepLink " . this.DarkIn . " cE0E0E0", this.Cfg.Hotkeys.DeepLink).OnEvent("Change", (*) => this.MakeDirty())

        ; === TAB 10: HELP ===
        Tabs.UseTab(10)
        HelpContent := "Справка не найдена."
        if FileExist("Lib\Help.txt") {
            try {
                HelpContent := FileRead("Lib\Help.txt", "UTF-8")
            }
        }
        this.UI.SetFont("s9", "Consolas")
        this.UI.Add("Edit", Format("x{1} y{2} w{3} h520 ReadOnly -Wrap {4} cE0E0E0", L.Pad, TabY + 40, GroupW, this.DarkIn), HelpContent)
        this.UI.SetFont("s10", "Segoe UI")

        ; === FOOTER ===
        Tabs.UseTab()
        FooterY := L.Height - L.BtnH - L.Pad
        this.UI.Add("Text", Format("x0 y{1} w{2} h1 0x10", FooterY - 15, L.Width))
        this.UI.Add("Button", Format("x{1} y{2} w150 h{3} Default", L.Pad, FooterY, L.BtnH), "💾 Сохранить").OnEvent("Click", (*) => this.AtomicSave())
        this.UI.Add("Button", Format("x+15 yp w120 h{1}", L.BtnH), "Отмена").OnEvent("Click", (*) => this.ConfirmClose())

        this.UpdateProviderHint(this.Cfg.AI.ActiveProvider)

        this.EnableBlur(this.UI.Hwnd)
        this.UI.Show(Format("w{1} h{2} Center", L.Width, L.Height))
    }

    ; --- ЛОГИКА РАБОТЫ ---

    TestConnection(*) {
        vals := this.UI.Submit(false)
        url := vals.EditUrl
        key := vals.EditKey

        if (url == "") {
            MsgBox("Ошибка: URL провайдера не может быть пустым.", "DesignOps", "Icon!")
            return
        }

        try {
            req := ComObject("WinHttp.WinHttpRequest.5.1")
            req.SetTimeouts(2000, 2000, 2000, 5000)
            req.Open("POST", url, true)
            req.SetRequestHeader("Content-Type", "application/json")

            if (key != "") {
                prefix := (InStr(url, "yandex") ? "Api-Key " : "Bearer ")
                req.SetRequestHeader("Authorization", prefix . key)
            }

            body := '{"model": "' . vals.EditModel . '", "messages": [{"role": "user", "content": "ping"}], "max_tokens": 1}'
            req.Send(body)

            if (req.WaitForResponse(5)) {
                if (req.Status == 200) {
                    MsgBox("✅ Соединение успешно! API отвечает.", "DesignOps", "64")
                } else {
                    MsgBox("⚠️ Сервер ответил ошибкой: " . req.Status . "`n" . req.ResponseText, "DesignOps", "Icon!")
                }
            } else {
                MsgBox("❌ Тайм-аут: Сервер не ответил вовремя.", "DesignOps", "Icon!")
            }
        } catch as e {
            MsgBox("❌ Ошибка соединения:`n" . e.Message, "DesignOps", "Icon!")
        }
    }

    CreateNewProfile(DDL) {
        SavedVals := this.UI.Submit(false)
        CurrentProv := DDL.Text
        this.Cfg.WriteProfile(CurrentProv, SavedVals.EditUrl, SavedVals.EditModel, SavedVals.EditKey, SavedVals.EditTemp, SavedVals.EditTime)

        NewName := InputBox("Введите имя нового профиля:", "New Profile", "w300 h130").Value
        if (NewName == "" || NewName == "Error") {
            return
        }

        for P in this.Cfg.ProvidersList {
            if (P = NewName) {
                MsgBox("Профиль с таким именем уже существует!")
                return
            }
        }
        this.Cfg.CreateProfile(NewName, CurrentProv)
        DDL.Delete()
        DDL.Add(this.Cfg.ProvidersList)
        DDL.Text := NewName
        this.RefreshPromptDDL()
        this.SwitchProvider(NewName)
        MsgBox("Профиль '" . NewName . "' создан.")
    }

    DeleteCurrentProfile(DDL) {
        global AppPrompts
        CurrentProv := DDL.Text
        if (this.Cfg.ProvidersList.Length <= 1) {
            MsgBox("Нельзя удалить последний профиль!", "Error", "Icon!")
            return
        }
        Result := MsgBox("Удалить профиль '" . CurrentProv . "'? Это действие необратимо.", "Delete", "YesNo Icon!")
        if (Result == "No") {
            return
        }

        this.Cfg.DeleteProfile(CurrentProv)

        for Name, Data in AppPrompts {
            if (Type(Data) == "Object" || Type(Data) == "Map") {
                if (HasProp(Data, "provider") && Data.provider == CurrentProv) {
                    Data.provider := ""
                    AppPrompts[Name] := Data
                }
            }
        }

        NewActive := this.Cfg.ProvidersList[1]
        this.LastSelectedProvider := NewActive

        DDL.Delete()
        DDL.Add(this.Cfg.ProvidersList)
        DDL.Text := NewActive

        this.RefreshPromptDDL()
        this.LoadProfileToUI(NewActive)

        MsgBox("Профиль удален.")
        this.MakeDirty()
    }

    RefreshPromptDDL() {
        try {
            PromptDDL := this.UI["PromptProvider"]
            PromptDDL.Delete()
            List := ["(Default)"]
            for P in this.Cfg.ProvidersList {
                List.Push(P)
            }
            PromptDDL.Add(List)
            PromptDDL.Choose(1)
        }
    }

    SwitchProvider(NewProvider) {
        SavedVals := this.UI.Submit(false)
        OldSection := "AI_" . this.LastSelectedProvider

        this.Cfg.WriteProfile(this.LastSelectedProvider, SavedVals.EditUrl, SavedVals.EditModel, SavedVals.EditKey, SavedVals.EditTemp, SavedVals.EditTime)
        this.LoadProfileToUI(NewProvider)

        this.LastSelectedProvider := NewProvider
        this.MakeDirty()
    }

    LoadProfileToUI(ProviderName) {
        NewProfile := this.Cfg.GetProviderProfile(ProviderName)
        this.UI["EditUrl"].Value := NewProfile.URL
        this.UI["EditModel"].Value := NewProfile.Model
        this.UI["EditKey"].Value := NewProfile.Key
        this.UI["EditTemp"].Value := NewProfile.Temp
        this.UI["EditTime"].Value := NewProfile.Timeout
        this.UpdateProviderHint(ProviderName)
    }

    UpdateProviderHint(Prov) {
        Hint := this.UI["ProvHint"]
        if InStr(Prov, "Yandex") {
            Hint.Text := "YandexGPT: Используйте 'gpt://folder_id/yandexgpt/latest'"
        } else if InStr(Prov, "LM Studio") {
            Hint.Text := "LM Studio: Обычно http://localhost:1234/v1/chat/completions"
        } else {
            Hint.Text := "Профиль: " . Prov
        }
    }

    BuildEditor(Title, DataMap, Prefix) {
        L := SettingsWindow.Layout
        if (Title != "") {
            this.UI.Add("Text", "x" . L.Pad . " y+20 Section cE0E0E0", Title)
        }

        LV := this.UI.Add("ListView", "xs y+10 w280 h400 -Hdr " . this.DarkIn . " cE0E0E0", ["Name"])
        this.UI.Add("Button", "x+10 yp w40 h40", "▲").OnEvent("Click", (*) => this.MoveRow(LV, -1))
        this.UI.Add("Button", "xp y+5 w40 h40", "▼").OnEvent("Click", (*) => this.MoveRow(LV, 1))

        this.UI.Add("Text", "x+20 ys cE0E0E0", "Name:")
        EName := this.UI.Add("Edit", Format("y+5 w{1} v{2}Name {3} cE0E0E0", L.LabelW, Prefix, this.DarkIn))

        EProv := ""
        CbIgn := ""

        if (Prefix == "Prompt") {
            this.UI.Add("Text", "y+15 cE0E0E0", "Preferred Provider (Optional):")
            ProvList := ["(Default)"]
            Loop this.Cfg.ProvidersList.Length {
                ProvList.Push(this.Cfg.ProvidersList[A_Index])
            }
            EProv := this.UI.Add("DropDownList", Format("y+5 w{1} vPromptProvider Choose1 {2} cE0E0E0", L.LabelW, this.DarkIn), ProvList)

            ; [NEW] Галочка для отключения контекста
            CbIgn := this.UI.Add("Checkbox", "y+10 vPromptIgnoreCtx cE0E0E0", "🚫 Ignore Context Rules (Чистый промпт)")
        }

        this.UI.Add("Text", "y+15 cE0E0E0", "Content:")
        EHeight := ((Prefix == "Prompt" || Prefix == "Agent" || Prefix == "Skill") ? 180 : 280)
        EBody := this.UI.Add("Edit", Format("y+5 w{1} h{2} v{3}Body +Multi {4} cE0E0E0", L.LabelW, EHeight, Prefix, this.DarkIn))

        BtnSave := this.UI.Add("Button", "xp y+20 w120 h" . L.BtnH, "Add/Update")
        BtnDel := this.UI.Add("Button", "x+10 yp w120 h" . L.BtnH, "Delete")

        this.RefreshLV(LV, DataMap)

        LV.OnEvent("ItemSelect", (*) => this.LoadItemToForm(LV, DataMap, EName, EBody, EProv, CbIgn))
        BtnSave.OnEvent("Click", (*) => this.SaveFormToItem(LV, DataMap, EName, EBody, EProv, CbIgn))
        BtnDel.OnEvent("Click", (*) => this.DeleteItemFromLV(LV, DataMap, EName, EBody))
    }

    BuildPluginEditor() {
        global AppPlugins
        L := SettingsWindow.Layout
        this.UI.Add("Text", "x" . L.Pad . " y+20 Section cE0E0E0", "Figma Plugins")
        LV := this.UI.Add("ListView", "xs y+10 w280 h400 -Hdr " . this.DarkIn . " cE0E0E0", ["Name"])
        this.UI.Add("Button", "x+10 yp w40 h40", "▲").OnEvent("Click", (*) => this.MoveRow(LV, -1))
        this.UI.Add("Button", "xp y+5 w40 h40", "▼").OnEvent("Click", (*) => this.MoveRow(LV, 1))

        this.UI.Add("Text", "x+20 ys cE0E0E0", "Menu Name:")
        EName := this.UI.Add("Edit", Format("y+5 w{1} vPName {2} cE0E0E0", L.LabelW, this.DarkIn))
        this.UI.Add("Text", "y+15 cE0E0E0", "Plugin Name (Figma):")
        ECmd := this.UI.Add("Edit", Format("y+5 w{1} vPCmd {2} cE0E0E0", L.LabelW, this.DarkIn))
        this.UI.Add("Text", "y+15 cE0E0E0", "Subcommand (Optional):")
        ESub := this.UI.Add("Edit", Format("y+5 w{1} vPSub {2} cE0E0E0", L.LabelW, this.DarkIn))

        BtnSave := this.UI.Add("Button", "xp y+20 w120 h" . L.BtnH, "Save")
        BtnDel := this.UI.Add("Button", "x+10 yp w120 h" . L.BtnH, "Delete")

        for Name in AppPlugins {
            LV.Add(, Name)
        }

        LV.OnEvent("ItemSelect", (*) => (Row := LV.GetNext(), (Row > 0 && AppPlugins.Has(LV.GetText(Row))) ? (Obj := AppPlugins[LV.GetText(Row)], EName.Value := LV.GetText(Row), ECmd.Value := Obj.Cmd, ESub.Value := Obj.Sub) : ""))
        BtnSave.OnEvent("Click", (*) => ((EName.Value != "") ? (AppPlugins[EName.Value] := { Cmd: ECmd.Value, Sub: ESub.Value }, this.UpdateLV(LV, EName.Value), this.MakeDirty()) : ""))
        BtnDel.OnEvent("Click", (*) => (Row := LV.GetNext(), (Row > 0) ? (AppPlugins.Delete(LV.GetText(Row)), LV.Delete(Row), this.MakeDirty()) : ""))
    }

    BuildAppEditor() {
        global AppList
        L := SettingsWindow.Layout
        this.UI.Add("Text", "x" . L.Pad . " y+20 Section cE0E0E0", "App Launcher")
        LV := this.UI.Add("ListView", "xs y+10 w280 h400 -Hdr " . this.DarkIn . " cE0E0E0", ["Name"])
        this.UI.Add("Button", "x+10 yp w40 h40", "▲").OnEvent("Click", (*) => this.MoveRow(LV, -1))
        this.UI.Add("Button", "xp y+5 w40 h40", "▼").OnEvent("Click", (*) => this.MoveRow(LV, 1))

        this.UI.Add("Text", "x+20 ys cE0E0E0", "Name:")
        EName := this.UI.Add("Edit", Format("y+5 w{1} vAName {2} cE0E0E0", L.LabelW, this.DarkIn))
        this.UI.Add("Text", "y+15 cE0E0E0", "Path (.exe):")
        EPath := this.UI.Add("Edit", Format("y+5 w{1} vAPath {2} cE0E0E0", L.LabelW - 85, this.DarkIn))
        this.UI.Add("Button", "x+5 yp-1 w80 h28", "Browse").OnEvent("Click", (*) => (S := FileSelect(3, EPath.Value, "Exe", "Apps (*.exe)"), (S != "") ? EPath.Value := S : ""))

        this.UI.Add("Text", "xp-255 y+20 cE0E0E0", "Hotkey:")
        HKKey := this.UI.Add("Hotkey", "y+5 w150 vAKey")

        BtnSave := this.UI.Add("Button", "xp y+30 w120 h" . L.BtnH, "Save")
        BtnDel := this.UI.Add("Button", "x+10 yp w120 h" . L.BtnH, "Delete")

        for Name in AppList {
            LV.Add(, Name)
        }

        LV.OnEvent("ItemSelect", (*) => (Row := LV.GetNext(), (Row > 0 && AppList.Has(LV.GetText(Row))) ? (Obj := AppList[LV.GetText(Row)], EName.Value := LV.GetText(Row), EPath.Value := Obj.Path, HKKey.Value := this.KeyToHuman(Obj.Key)) : ""))
        BtnSave.OnEvent("Click", (*) => ((EName.Value != "") ? (AppList[EName.Value] := { Path: EPath.Value, Key: HKKey.Value }, this.UpdateLV(LV, EName.Value), this.MakeDirty()) : ""))
        BtnDel.OnEvent("Click", (*) => (Row := LV.GetNext(), (Row > 0) ? (AppList.Delete(LV.GetText(Row)), LV.Delete(Row), this.MakeDirty()) : ""))
    }

    ; --- DATA HELPERS ---

    LoadItemToForm(LV, DataMap, EName, EBody, EProv, CbIgn := "") {
        Row := LV.GetNext()
        if (Row == 0) {
            return
        }
        Key := LV.GetText(Row)
        if !DataMap.Has(Key) {
            return
        }
        Val := DataMap[Key]
        EName.Value := Key

        if (CbIgn) {
            CbIgn.Value := 0
        }

        if (Type(Val) == "String") {
            EBody.Value := Val
            if (EProv) {
                EProv.Choose(1)
            }
        } else {
            EBody.Value := Val.text
            if (EProv) {
                try {
                    EProv.Text := (HasProp(Val, "provider") && Val.provider != "" ? Val.provider : "(Default)")
                } catch {
                    EProv.Choose(1)
                }
            }
            if (CbIgn && HasProp(Val, "ignore_context")) {
                CbIgn.Value := Val.ignore_context
            }
        }
    }

    SaveFormToItem(LV, DataMap, EName, EBody, EProv, CbIgn := "") {
        Name := EName.Value
        if (Name == "") {
            return
        }
        if (EProv) {
            Prov := EProv.Text
            if (Prov == "(Default)") {
                Prov := ""
            }
            Ign := (CbIgn && CbIgn.Value) ? 1 : 0

            DataMap[Name] := { text: EBody.Value, provider: Prov, ignore_context: Ign }
        } else {
            DataMap[Name] := EBody.Value
        }
        this.RefreshLV(LV, DataMap)
        this.MakeDirty()
    }

    DeleteItemFromLV(LV, DataMap, EName, EBody) {
        Row := LV.GetNext()
        if (Row > 0) {
            DataMap.Delete(LV.GetText(Row))
            LV.Delete(Row)
            EName.Value := ""
            EBody.Value := ""
            this.MakeDirty()
        }
    }

    RefreshLV(LV, MapObj) {
        LV.Delete()
        for Name in MapObj {
            LV.Add(, Name)
        }
    }

    UpdateLV(LV, Name) {
        Found := false
        Loop LV.GetCount() {
            if (LV.GetText(A_Index) = Name) {
                Found := true
                break
            }
        }
        if !Found {
            LV.Add(, Name)
        }
    }

    MoveRow(LV, Dir) {
        Row := LV.GetNext()
        if (Row = 0) || (Row + Dir < 1) || (Row + Dir > LV.GetCount()) {
            return
        }
        Text := LV.GetText(Row)
        LV.Delete(Row)
        LV.Insert(Row + Dir, , Text)
        LV.Modify(Row + Dir, "Select Focus")
        this.MakeDirty()
    }

    AddVisualHotkey(Label, KeyVal, VarName, Pos) {
        this.UI.Add("Text", Pos . " cE0E0E0", Label)
        this.UI.Add("Hotkey", "y+5 w150 v" . VarName, this.KeyToHuman(KeyVal)).OnEvent("Change", (*) => this.MakeDirty())
    }

    KeyToHuman(HK) {
        if InStr(HK, "SC") {
            try {
                Code := RegExReplace(HK, "[!^+]+", "")
                return RegExReplace(HK, "SC\w+", "") . GetKeyName(Code)
            } catch {
                return HK
            }
        }
        return HK
    }

    ; --- WINAPI VISUALS ---

    SetDarkTheme() {
        try {
            DllCall(GetProcAddress(GetModuleHandle("uxtheme"), 135), "Int", 2)
            DllCall("dwmapi\DwmSetWindowAttribute", "Ptr", this.UI.Hwnd, "Int", 20, "Int*", 1, "Int", 4)
        }
    }

    EnableBlur(Hwnd) {
        try {
            DllCall("dwmapi\DwmSetWindowAttribute", "Ptr", Hwnd, "Int", 38, "Int*", 2, "Int", 4)
            DllCall("dwmapi\DwmSetWindowAttribute", "Ptr", Hwnd, "Int", 33, "Int*", 2, "Int", 4)
        }
    }

    MakeDirty() {
        this.IsDirty := true
    }

    ConfirmClose() {
        if (this.IsDirty) {
            if (MsgBox("Сохранить изменения перед закрытием?", "DesignOps", "YesNo Icon!") = "Yes") {
                this.AtomicSave()
            } else {
                this.UI.Destroy()
            }
        } else {
            this.UI.Destroy()
        }
    }

    AtomicSave() {
        Saved := this.UI.Submit(false)
        CurProv := Saved.ProvChoice
        CurSec := "AI_" . CurProv

        this.Cfg.WriteProfile(CurProv, Saved.EditUrl, Saved.EditModel, Saved.EditKey, Saved.EditTemp, Saved.EditTime)

        IniWrite(Saved.CbSound, this.Cfg.IniFile, "Main", "UseSounds")
        IniWrite(CurProv, this.Cfg.IniFile, "AI_General", "ActiveProvider")
        IniWrite(Saved.HKAIMenu, this.Cfg.IniFile, "Hotkeys", "KeyAIMenu")
        IniWrite(Saved.HKSnip, this.Cfg.IniFile, "Hotkeys", "KeySnippetMenu")
        IniWrite(Saved.HKAgent, this.Cfg.IniFile, "Hotkeys", "KeyAgentMenu")
        IniWrite(Saved.HKSkill, this.Cfg.IniFile, "Hotkeys", "KeySkillMenu")
        IniWrite(Saved.HKBufferSave, this.Cfg.IniFile, "Hotkeys", "KeyPromptBufferSave")
        IniWrite(Saved.HKBufferMenu, this.Cfg.IniFile, "Hotkeys", "KeyPromptBufferMenu")
        IniWrite(Saved.HKPlug, this.Cfg.IniFile, "Hotkeys", "KeyPluginMenu")
        IniWrite(Saved.HKCase, this.Cfg.IniFile, "Hotkeys", "KeyCaseSwitch")
        IniWrite(Saved.HKDeepLink, this.Cfg.IniFile, "Hotkeys", "KeyDeepLink")

        this.Cfg.SaveJsonData()
        MsgBox("Настройки успешно обновлены!", "DesignOps", "64")
        Reload()
    }
}

; --- СИСТЕМНЫЕ УТИЛИТЫ ---
GetModuleHandle(Name) {
    return DllCall("GetModuleHandle", "Str", Name, "Ptr")
}

GetProcAddress(Handle, Name) {
    if (Type(Name) == "Integer") {
        return DllCall("GetProcAddress", "Ptr", Handle, "Ptr", Name, "Ptr")
    }
    return DllCall("GetProcAddress", "Ptr", Handle, "AStr", Name, "Ptr")
}
