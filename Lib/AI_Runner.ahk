; ==============================================================================
; 🤖 AI WORKER (STANDALONE PROCESS)
; VERSION: 22.2 (Timeouts & Logging)
; DESCRIPTION: Полностью изолированный процесс с таймаутами HTTP.
; ==============================================================================
#Requires AutoHotkey v2.0
#NoTrayIcon
FileEncoding "UTF-8"

; [CRITICAL] Подключаем библиотеку JSON
#Include "JSON.ahk"

stdin := FileOpen("*", "r", "UTF-8")
stdout := FileOpen("*", "w", "UTF-8")

LogWorker(Msg) {
    try FileAppend(FormatTime(, "HH:mm:ss") . " | " . Msg . "`n", "AI_Runner.log", "UTF-8")
}

LogWorker("--- NEW SESSION ---")
LogWorker("Worker Started. PID: " . ProcessExist())

Loop {
    try {
        if (stdin.AtEOF) {
            Sleep 20
            continue
        }

        Line := stdin.ReadLine()

        if (Line == "" && stdin.AtEOF) {
            LogWorker("Parent closed pipe. Exiting.")
            ExitApp
        }

        if (Line != "") {
            LogWorker("Received Request. Parsing...")
            try {
                Req := JSON.Parse(Line)
                LogWorker("Request: " . Req["url"])

                ResponseText := MakeRequestWorker(Req)

                OutputResponseWorker(ResponseText)
            } catch as e {
                LogWorker("Error processing loop: " . e.Message)
                OutputResponseWorker("Error: Worker Logic Failed (" . e.Message . ")")
            }
        }
        Sleep 20
    } catch as e {
        LogWorker("Critical Loop Crash: " . e.Message)
        Sleep 500
    }
}

OutputResponseWorker(Text) {
    try {
        ResultObj := Map("text", Text)
        ResultJson := JSON.Stringify(ResultObj, 0)
        stdout.Write(ResultJson . "`n")
        stdout.Read(0)
    } catch as e {
        LogWorker("Failed to write to Stdout: " . e.Message)
        ExitApp
    }
}

MakeRequestWorker(Req) {
    Url := Req["url"]
    Key := Req["key"]
    Payload := Req["payload"]
    IsYa := Req["isYa"]

    try {
        req := ComObject("WinHttp.WinHttpRequest.5.1")
        req.Open("POST", Url, true)
        req.SetRequestHeader("Content-Type", "application/json; charset=utf-8")
        req.SetRequestHeader("Accept", "application/json")

        if (Key != "") {
            Prefix := IsYa ? "Api-Key " : "Bearer "
            req.SetRequestHeader("Authorization", Prefix . Key)
        }

        req.SetTimeouts(2000, 2000, 5000, 45000)

        Size := StrPut(Payload, "UTF-8") - 1
        RawBuf := Buffer(Size)
        StrPut(Payload, RawBuf, "UTF-8")

        Arr := ComObjArray(0x11, Size)
        pData := 0
        DllCall("oleaut32\SafeArrayAccessData", "Ptr", ComObjValue(Arr), "Ptr*", &pData)
        DllCall("RtlMoveMemory", "Ptr", pData, "Ptr", RawBuf.Ptr, "Ptr", Size)
        DllCall("oleaut32\SafeArrayUnaccessData", "Ptr", ComObjValue(Arr))

        req.Send(Arr)

        if !req.WaitForResponse(45) {
            return "Error: Request Timeout (Server is slow or loading model)"
        }

        try {
            RespArr := req.ResponseBody
            pData := 0
            DllCall("oleaut32\SafeArrayAccessData", "Ptr", ComObjValue(RespArr), "Ptr*", &pData)
            Len := RespArr.MaxIndex() + 1
            Response := StrGet(pData, Len, "UTF-8")
            DllCall("oleaut32\SafeArrayUnaccessData", "Ptr", ComObjValue(RespArr))
        } catch {
            Response := req.ResponseText
        }

        try {
            Obj := JSON.Parse(Response)
        } catch {
            return "Error: API Invalid JSON"
        }

        Text := ""
        if (IsYa) {
            if (Obj.Has("result") && Obj["result"].Has("alternatives"))
                Text := Obj["result"]["alternatives"][1]["message"]["text"]
            else if (Obj.Has("error"))
                Text := "Yandex: " . (Obj["error"].Has("message") ? Obj["error"]["message"] : "Unknown")
        } else {
            if (Obj.Has("choices"))
                Text := Obj["choices"][1]["message"]["content"]
            else if (Obj.Has("error"))
                Text := "API Error: " . (Obj["error"].Has("message") ? Obj["error"]["message"] : "Unknown")
        }
        return (Text != "") ? Text : "Empty Response"
    } catch as e {
        return "HTTP Error: " . e.Message
    }
}