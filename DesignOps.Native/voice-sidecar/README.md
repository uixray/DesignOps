# Optional voice sidecar для DesignOps Native

Этот каталог добавляет два облачных голосовых сценария: потоковую диктовку Yandex SpeechKit v3 и Yandex Realtime-ассистента с голосовым ответом. Обычные локальные инструменты DesignOps работают без него. Sidecar поставляется исходным Python-кодом; Python, зависимости, микрофон и собственные учётные данные Yandex пользователь настраивает отдельно.

Код адаптирован из legacy `backend.py`: сохранены SpeechKit request/response schema и realtime audio/session configuration. Убраны запись встреч, WAV-архив, браузерный WebSocket proxy, перевод, типографика, тестовое распознавание и автоматическая отправка распознанного текста в OpenRouter. Текст после диктовки возвращается в Native для просмотра и исправления.

## Установка на Windows

Рекомендуемая среда: Windows 10/11, Python **3.11 x64**, доступ Windows к микрофону для desktop-приложений. Код требует Python 3.11+, но совместимость аудиопакетов с другими версиями Python необходимо проверить отдельно. Для Realtime нужны также доступный аудиовыход и поддерживаемая модель в аккаунте Yandex.

Откройте PowerShell **в папке `voice-sidecar` из распакованного ZIP**:

```powershell
py -3.11 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements-voice.txt
Copy-Item -LiteralPath .env.example -Destination .env
notepad.exe .env
```

В `.env` заполните `YANDEX_API_KEY` **или** `YANDEX_IAM_TOKEN`; для Realtime также нужен `YANDEX_FOLDER_ID`. Пример не содержит действующих учётных данных. Модуль использует отдельный `.env`: ключи AI-провайдеров из Native автоматически сюда не передаются. `.env` хранится обычным локальным текстовым файлом, поэтому его нельзя включать в архивы проекта, экспорт библиотек и отчёты об ошибках.

Сервисному аккаунту нужны права на соответствующие API. Для диктовки используется роль `ai.speechkit-stt.user`; авторизацию и доступ Realtime настройте по официальной инструкции. Облачные запросы оплачиваются по условиям вашего Yandex-аккаунта. Официальные инструкции: [SpeechKit v3 с микрофоном](https://aistudio.yandex.ru/docs/ru/speechkit/stt/api/microphone-streaming.html), [Realtime agent](https://aistudio.yandex.ru/ru/docs/ai-studio/operations/agents/voice-text-agent).

Проверьте импорты и локальную конфигурацию без микрофона и сетевых запросов:

```powershell
.\.venv\Scripts\python.exe -c "import pyaudiowpatch, grpc, websockets; import yandex.cloud.ai.stt.v3.stt_pb2; import yandex.cloud.ai.stt.v3.stt_service_pb2_grpc"
.\.venv\Scripts\python.exe backend.py --check
```

`--check` выводит только готовность импортов и имя сервиса, не проверяет ключ или облачное распознавание. `audioInstalled`, `speechkitInstalled` и `realtimeInstalled` должны быть `true` для обоих голосовых сценариев. Если установленный `yandexcloud` не предоставляет `yandex.cloud.ai.stt.v3`, выполните генерацию клиентских модулей по [официальному примеру](https://aistudio.yandex.ru/docs/ru/speechkit/stt/api/microphone-streaming.html) и установите результат в выбранное venv. Код protobuf в публичный ZIP не включён.

В Native откройте **Горячие клавиши и модули → Модули и голос**:

- Python: полный путь к `voice-sidecar\.venv\Scripts\python.exe`.
- Backend: полный путь к `voice-sidecar\backend.py`.
- Адрес: `http://127.0.0.1:8765` (или одинаковый порт в Native и `.env`).

Native может запустить настроенный sidecar при явной голосовой команде. Для ручного запуска:

```powershell
.\.venv\Scripts\python.exe backend.py
```

Остановка ручного процесса — Ctrl+C в его консоли. Для смены микрофона можно задать локальный индекс PyAudio в `VOICE_MIC_DEVICE_INDEX`; пустое значение использует Windows default input. Сам индекс между подключениями устройств может измениться. Аудиозахват использует моно PCM 16 kHz; конкретный драйвер должен поддерживать этот формат.

## Приватность и жизненный цикл

- Запуск процесса, импорт модуля, `--check` и `/health` не открывают микрофон и не прогревают облачное соединение. Микрофон включается только явной командой старта диктовки или ассистента.
- Аудио отправляется в Yandex в активной сессии; записей WAV, расшифровок и истории на диске sidecar не создаёт. В памяти остаётся текст текущей диктовки; после `/dictation/stop` он удаляется из состояния sidecar и возвращается Native. Native может показывать/сохранять результат по собственным действиям пользователя.
- Одновременно допускается одна голосовая сессия. Длительность аудиосессии ограничена приблизительно 295 секундами. Остановка отменяет gRPC/Realtime работу и закрывает аудиоустройства. Если драйвер не подтвердил закрытие, API сохраняет состояние `stopping`; завершите управляемый процесс, прежде чем начинать новую запись.
- HTTP слушает **только 127.0.0.1**. Разрешены локальные Host, для POST требуется JSON; запросы с `Origin`/`Sec-Fetch-Site` отклоняются. CORS и браузерная панель отсутствуют. Другие локальные native-процессы того же компьютера могут обращаться к этому API; полноценной аутентификации локальных клиентов здесь нет.
- Endpoint SpeechKit/Realtime закреплён в коде. Изменение `VOICE_BACKEND_HOST`, cloud endpoint или режима stub/auto в окружении не меняет эти ограничения. Ответы ошибок не содержат сырые сообщения провайдера, ключи или расшифровки; request logging отключён.

## Контракт и проверка

| Метод | Route | Назначение |
|---|---|---|
| GET | `/health` | `service=designops-voice`, `dictationMode=speechkit`, availability импортов |
| GET | `/dictation/partial` | `ok`, `active`, `partial`, `error` |
| POST | `/dictation/start` | Старт SpeechKit по явной команде |
| POST | `/dictation/stop` | Остановка, `active=false`, распознанный `text`; незавершённая остановка — HTTP 503 |
| GET | `/assistant/status` | Состояние Realtime |
| POST | `/assistant/start`, `/assistant/stop`, `/assistant/toggle` | Управление Realtime |

`requirements-voice.txt` сохраняет диапазоны версий (`>=`) исходного проекта для используемых пакетов. **Это не lockfile и не доказательство успешной установки зависимостей.** После проверки чистого venv можно сохранить личный lock командой `python -m pip freeze > requirements.local-lock.txt`; такой файл не добавляется в дистрибутив автоматически.

В source-каталоге доступны offline unit tests (`python -B -m unittest discover -s tests -v`): контракт Native, блокировка браузерных запросов, отсутствие stub fallback, parser partial/final, остановка и очистка состояния с подменённым recognizer. Тесты не открывают HTTP socket, микрофон, динамики и соединение с провайдером. `tests/` не требуется в пользовательском ZIP.

До подтверждения голосовой совместимости остаются отдельные проверки: установка зависимостей в чистом Python 3.11 venv; реальные SpeechKit partial/final; оба hold-to-talk сочетания; отмена во время подключения; остановка при выключении модуля и выходе; Realtime mic/playback; освобождение микрофона при ошибке драйвера. Эти проверки не заменяются сборкой Native или offline-тестами sidecar.

В пользовательский ZIP включаются только `backend.py`, `requirements-voice.txt`, `README.md`, `.env.example`. Папки `.venv`, `tests`, `.env`, кэш Python, ключи и аудиофайлы в этот список не входят.
