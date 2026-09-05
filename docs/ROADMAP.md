# DesignOps — полный функциональный roadmap

Обновлено: 5 сентября 2026 года. Цель: бесплатная утилита для дизайнеров и законченный продуктовый кейс.

Этот документ учитывает весь найденный функциональный замысел: существующий AHK-инструмент, Python contracts, Tauri UI-прототип, планы Windows Native, AI/media и расшифровок. Наличие функции в legacy или макете не означает её наличие в Native-релизе. Этапы — порядок реализации и проверки, не обещание календарных дат.

## Текущая версия

[0.1.0-preview.1](https://github.com/uixray/DesignOps/releases/tag/v0.1.0-preview.1) — узкая офлайн-типографика для Windows 11 x64: ручной ввод → RU/EN → сравнение → явное копирование. Сохраняются настройки; реализованы tray и основной хоткей. 64 unit-теста и изолированный WPF smoke проходят. Полная проверка настоящих hotkey/clipboard/tray, разных приложений и чистой Windows ещё открыта. Сборка неподписанная.

[Инструкция](../DesignOps.Native/README.md) · [Ограничения и проверка](PREVIEW-VALIDATION.md)

## Правила развития

- Windows Native на WPF/.NET 10 — текущая реализация. AHK сохраняет старые сценарии; Tauri остаётся источником UX-требований. Параллельно переписывать один продукт в трёх оболочках не планируется.
- Offline core бесплатен и запускается без аккаунта/API-ключей. Облачные AI/media модули опциональны, используют ключи пользователя; стоимость провайдера не обещается включённой в бесплатную утилиту.
- Сначала R1–R5 и полезный Windows 1.0. Затем выбор следующего модуля по фактическому использованию. Все поздние функции остаются в реестре, даже если их старт зависит от исследования.
- Private inputs, API keys, архивы, локальные настройки и история clipboard не входят в исходники или дистрибутив. Чтение источника и запись во внешний сервис имеют разные разрешения.
- Для неоднозначных интеграций сначала небольшой discovery/prototype, затем спецификация. Название интеграции не подменяет список работающих действий.

## Реестр всех функций

Статусы на дату документа: **Native** — активный новый путь; **legacy** — прежняя AHK/Python реализация; **core** — отдельная логика без полного UI/runtime; **mock** — макет; **план** — реализации не обнаружено. Favorites для символов, лимиты и некоторые recovery-механизмы — предлагаемые уточнения реализации, а не исторически завершённые функции.

| ID | Функция | Состав | Сейчас | Этап |
|---|---|---|---|---|
| F01 | Окно, tray, Design Mode | Показать/скрыть; включить/приостановить; статус; выход; один экземпляр; запуск с Windows по выбору. | Частично Native; часть системной приёмки открыта | R1 |
| F02 | Глобальный вход и сочетания | Обычная клавиатура; переназначение всех команд; включение binding; конфликты; RU/EN layout; denylist игр/терминалов; совместимость AHK и F15–F19 от мыши. | Один хоткей Native; остальное legacy/plan | R1–R2 |
| F03 | Окна у курсора | HUD состояния; удержание в рабочей области; DPI; два монитора; клавиатурная навигация; восстановление фокуса. | План; Tauri positioning — mock | R1/R5 |
| F04 | Выделение и clipboard | Явный opt-in capture; rich clipboard; sequence/focus checks; сериализация команд; cancel/busy; подтверждённая вставка; undo или copy-only fallback. | Native copy-only; capture/paste требуют реализации | R1 |
| F05 | Настройки и восстановление | Атомарное сохранение; schema migration; primary→backup→defaults; повреждённый/future файл; reset; экспорт без ключей. | Частично Native и pure core | R1/R4 |
| F06 | Реестр модулей | ID/version/entrypoint/dependencies/hotkeys/stability; реальный enable/disable; освобождение ресурсов; safe mode; изоляция ошибок. | Python contract; runtime integration отсутствует | R4 |
| F07 | Панель модулей | Категории/поиск; active/disabled/unavailable/error; toggles; apply/reload; зависимости; документация; диагностика. | Прототип/план | R4 |
| F08 | Полная типографика | Базовые RU/EN правила; en/em dash и минус; диапазоны; короткие предлоги и инициалы; NBSP/узкий NBSP; вложенные кавычки; апостроф; технические protected spans. | Базовое Native; расширение legacy/core/plan | R2 |
| F09 | Визуальная таблица символов | Категории, поиск, recent/favorites, название/Unicode/shortcut; кавычки; три тире/минус; NBSP/thin/narrow NBSP; combining acute; стрелки; ✓×№°±≈≠≤≥; ©®™§¶; €£$₽¢; ‰½⅓¼∞·²³; ⌃⌥⇧⌘. | Legacy/catalog; Tauri UI без вставки | R2 |
| F10 | Wrap selection | Русские/вложенные/английские кавычки, круглые/квадратные/фигурные скобки, inline code; без выделения — пара и курсор внутри. | Четыре wrap-контракта pure core; runtime и расширения — план | R2 |
| F11 | Text/UI copy helpers | Смена регистра; удаление двойных пробелов; число+единица; шаблон диапазона; статусы Готово/Ошибка; стрелка перехода. | Legacy/план | R2 |
| F12 | Сниппеты | 10–15 стартовых UI-шаблонов; поиск/редактирование/категории; собственные записи; preview/copy; безопасная вставка после F04. | Legacy | R3 |
| F13 | Библиотеки промптов | AI Prompts, Agents, Skills; редактирование; меню; выбор профиля; инструкции активного приложения. Agents/Skills здесь — текстовые библиотеки. | Legacy | R3 |
| F14 | Prompt Composer | Role/task/output/constraints, свободный контекст, live preview, блоки и recipes, уровень модели; окно у курсора; копирование и Markdown export; Generate full prompt: шаблон → AI → повторно используемый промпт (R6). | Legacy; Tauri local mock | R3 |
| F15 | Prompt Buffer | Явное добавление выделения во время другой задачи; save/open/clear; просмотр перед использованием; импорт/экспорт; лимиты хранения. | Legacy | R3 |
| F16 | Миграция данных | Импорт data.json/INI: snippets/prompts/agents/skills/recipes, app rules, bindings/provider profiles; preview конфликтов; backup; Observe/Partial/Primary coexistence с AHK; выбранная voice-конфигурация .env переносится отдельно в R7. | План | R4 |
| F17 | Названия и форматы ссылок | Browser/clipboard metadata и opt-in HTTP title/OG; очистка entities/suffix/пробелов; original+editable preview; Markdown/plain/title/URL/custom template; domain/path/manual fallback. | Pure core, сетевой adapter не подключён | R4 |
| F18 | Поиск и запуск приложений | Command palette сначала для локальных приложений; пользовательские launchers; аргументы как данные; открытие выбранного результата. | Legacy launchers; search mock | R1/R9 |
| F19 | Шпаргалка хоткеев | Личные глобальные сочетания плюс проверенные shortcuts активного приложения; карта scope/source; поддерживаемые основные приложения. | Legacy map; contextual overlay — план | R12 |
| F20 | Radial menu | Один уровень; flick и click/keyboard fallback; быстрые действия; дополнительные варианты отдельным popup. | Tauri click mock; flick не реализован | R12 |
| F21 | Темы | Modern, classic, retro, glass; общие токены; контраст; reduced motion; системный fallback прозрачности; консистентность окон. | Один Native стиль; остальное план | R12 |
| F22 | Провайдеры и секреты | OpenAI-compatible, OpenRouter, Yandex, LM Studio/Ollama; profiles; доступные модели; явный fallback; timeout/cancel; локальное защищённое хранение ключей; лимиты затрат. | Legacy routing; native план | R6 |
| F23 | AI text tools | Генерация по промпту; cleanup, tone/style, сокращение и редактирование; AI typography как отдельный режим; сравнение original/result. | Legacy | R6 |
| F24 | Перевод | Перевод выделения; RU→EN/EN→RU; выбор целевого языка; глоссарий; сохранение имён/URL/кода; согласованный provider fallback. | Legacy translation; chooser/glossary planned | R6 |
| F25 | Command Mode | Hotkey → команда текстом или диктовкой → preview; сократить/формальнее/перевести/подготовить задачу. Внешняя запись — отдельное подтверждённое действие. | План | R6/R7 |
| F26 | Диктовка RU/EN | Push-to-talk и toggle; microphone picker; уровень звука; partial/final; cancel; silence-pause; cleanup отдельно; явный итог; device/auth diagnostics. | Экспериментальный legacy; Native не подключён | R7 |
| F27 | Realtime voice assistant | Микрофон и воспроизведение; диалог; toggle/stop; interruption; ясный статус/ошибки; освобождение устройства. | Экспериментальный legacy | R7 |
| F28 | OCR | Изображение clipboard, выбранный файл или screenshot → распознавание → editable preview → copy/Markdown; выбор области/источника до передачи. | План | R8 |
| F29 | Озвучка (TTS) | Выделенный текст → воспроизвести или сохранить аудио; голос/язык; stop; отдельная функция от realtime assistant. | План | R8 |
| F30 | Генерация изображений | Выделенный prompt/Composer → preview и файл; размер, стиль, reference image, presets; указание модели и источников. | План | R11 |
| F31 | Генерация видео | Text-to-video и поддерживаемые reference inputs; очередь; progress/polling; cancel если поддержан; файлы результата; уведомления. | План | R11 |
| F32 | Долгие задания | Job ID, pending/running/completed/failed/cancelled; durable journal; retries без двойной оплаты; восстановление после рестарта; лимиты диска и затрат. | План | R6 foundation/R10–R11 |
| F33 | Единый поиск | Figma files, Obsidian notes, Linear tasks, Eagle library; группировка по источникам; независимые loading/error; открытие результата; refresh/cache/index policy. | Tauri fixtures/mock | R9 |
| F34 | Figma | URL→desktop; plugin launcher; поиск файлов/навигация; read-first adapter. Запись макетов требует отдельно определённого workflow. | Узкие legacy helpers; остальное план | R9 |
| F35 | Eagle | Иконки и ссылки первыми; поиск и открытие; переключение библиотек; локальная доступность; item ID для импорта записи. | План | R9/R10 |
| F36 | Obsidian | Поиск в выбранных папках; открытие заметки; согласованный Markdown export; исключения приватных источников. | План | R9 |
| F37 | Linear | Поиск/открытие задач; черновик из команды или расшифровки; preview поля/проекта перед созданием; без автоматической отправки бесед. | План | R9/R10 |
| F38 | VS Code | Уточнить сценарии open-file/workspace/команд и допустимый контекст; затем один adapter; отсутствие shell-интерполяции пользовательского текста. | План с открытой спецификацией | R9 |
| F39 | Браузер | Активная ссылка/title и открытие результатов; границы доступа к вкладке; private/auth URL; явный выбор браузера. | План с открытой спецификацией | R9 |
| F40 | Notion Calendar | Сначала сценарий и доступный официальный API/deeplink; зафиксировать поддерживаемые действия и fallback. | План с открытой спецификацией | R9 discovery |
| F41 | AI agents integration | Определить конкретный запуск/передачу контекста, adapter contract и разрешения. Отдельно от текстовых библиотек Agents/Skills. | План с открытой спецификацией | R9 discovery |
| F42 | Link router | Предлагаемый выбор приложения по типу ссылки; правила/исключения; browser fallback; системная регистрация только opt-in и с отменой. | Legacy Figma subset; общий router planned | R9 |
| F43 | Запись разговоров | Mic + настоящий WASAPI loopback; выбор устройства; старт/пауза/стоп; индикация; запись частями на диск; восстановление при сбое. | Legacy mic-only prototype | R10 |
| F44 | Импорт и расшифровка | Локальный файл/Eagle item; WebM conversion; async SpeechKit submit/poll/result; timestamps/diarization; raw transcript; длительные записи. | Offline prepare/format only | R10 |
| F45 | Облачная очистка | Согласованный регион/проект; временные объекты; журнал cleanup; удаление при успехе/ошибке; reconciliation после рестарта; честный статус неудалённого объекта. | План | R10 |
| F46 | Частный архив | Рабочие и личные контексты; каталог/поиск; исходный transcript отдельно от summary/tasks; место хранения, доступ, срок и audio retention до реализации. | Требование подтверждено; runtime отсутствует | R10 |
| F47 | Итоги и задачи беседы | Опциональные summary/decisions/action items со ссылками на timestamps; отделение интерпретации от речи; preview/export; никаких автоматических внешних публикаций. | Legacy placeholder; план | R10 |
| F48 | Хранилище и экспорт | Версионированные схемы; JSON/Markdown portability; SQLite для каталогов/очередей после обоснования; no-overwrite/backup/recovery; раздельные пользовательские данные. | Частично Native settings; остальное план | R4/R9/R10 |
| F49 | Onboarding и помощь | Первый результат без настройки API; пример; поиск по справке; shortcuts; troubleshooting; понятный режим offline/online; RU UI, базовая EN инструкция. | Частичный Native preview/legacy help | R5 |
| F50 | Качество и доступность | Клавиатура, focus order, screen reader labels, контраст, DPI/мониторы, responsiveness; настоящие supported-app и clean-Windows проверки. | Unit/isolated WPF evidence; manual gates открыты | R1/R5 |
| F51 | Поставка и доверие | Versioned portable ZIP, checksums, licenses; CI; installer; publisher signing; upgrade/uninstall; чистый source; release notes и known issues. | Локальный ZIP есть; публичный prerelease — текущий этап | R0/R5 |
| F52 | Обновления и каналы | Stable/preview; ручное обновление сначала; затем проверяемый manifest/signature, opt-in updater, rollback; WinGet/Store после готовности. | План | R13 |
| F53 | Пилот, раздача и поддержка | 5 сессий; 5–10 участников; consent/feedback; crash report без текста/ключей; страница загрузки; согласованные объявления; кейс с реальными метриками. | Kit готов; наблюдений 0 | R5/R13 |
| F54 | Linux и macOS | Переиспользовать независимое core; проверить системный ввод/permissions/packaging; выбрать подходящую оболочку; отдельная поддержка каждой ОС. | Дальний план; WPF остаётся Windows-only | R14 |


## Этапы и критерии готовности

Оценки ниже — оставшаяся работа одного опытного разработчика, включая локальные тесты и документацию. Ожидание участников, выпуск сертификата, модерация Store, оплата API и дальнейшая поддержка не включены. R9/R14 имеют особенно высокую неопределённость; после discovery их нужно переоценить.

| Этап | Результат | Зависимости | Работа |
|---|---|---|---:|
| R0 · сейчас | Публичный 0.1.0 preview: source, ZIP, SHA-256, инструкция, known limitations | Готовый локальный preview | Выпуск текущего пакета |
| R1 · основание | Надёжный desktop ввод, настройки, hotkeys и command entry | R0 | 24–40 ч |
| R2 · текст | Полная типографика, визуальные символы, wrap и UI copy helpers | R1 | 32–48 ч |
| R3 · библиотеки | Сниппеты, промпты, Composer, Buffer | R1; вставка через F04 | 32–48 ч |
| R4 · модули и данные | Module lifecycle, settings panel, link titles, миграция | R1; R2/R3 для первых модулей | 32–48 ч |
| R5 · Windows 1.0 | Доступность, clean install, стабильная поставка, пилот и кейс | R1–R4; реальные наблюдения | 40–64 ч |
| R6 · AI text | Providers/secrets/jobs, AI text, перевод/глоссарий, typed Command Mode | R4; основной сценарий прошёл R5 | 56–96 ч |
| R7 · голос | RU/EN диктовка, voice Command Mode, realtime assistant | R6 и аудиопрототип | 72–120 ч |
| R8 · OCR/TTS | Изображение→текст и текст→аудио | R6 | 40–64 ч |
| R9 · интеграции | App search, link router, четыре поисковых источника, точечные adapters | R4; credentials foundation R6 для online sources | 80–128 ч |
| R10 · разговоры | Импорт/запись, async STT, cleanup и частный архив | R6/F32; R7 для mic; R9 только для Eagle/Linear/Obsidian действий | 96–160 ч |
| R11 · media | Генерация изображений и асинхронного видео | R6/F32; API discovery | 72–120 ч |
| R12 · дополнительный UX | Contextual cheatsheet, radial/flick, четыре темы | Стабильный registry и команды R4/R5 | 40–64 ч |
| R13 · доставка | Preview/stable channels, updater, WinGet/Store feasibility, поддержка | R5 и проверенный signing path | 40–64 ч |
| R14 · другие ОС | Linux/macOS spike, решение по оболочке, первая отдельная поставка | Подтверждённый спрос, стабильные core contracts | 160–280 ч предварительно |

### R1 — основание desktop-сценариев

1. Пройти реальную матрицу tray/single instance/restart/hotkey/clipboard на чистой Windows и исправить найденное.
2. Ввести общий command execution context: исходное приложение, отмена, запрет конкурентных вставок, время жизни результата.
3. Добавить opt-in capture и подтверждённый paste только для проверенных приложений; при сомнении показывать copy-only.
4. Завершить lifecycle настроек и hotkeys, denylist, autostart opt-in, ordinary-keyboard entry и coexistence.

**Готово:** ни один из сценариев busy/cancel/focus-change/double-trigger/hold не теряет исходные данные и не вставляет результат в неизвестное окно. При конфликте старый hotkey остаётся доступен. Проверены Figma, браузер, Telegram, Obsidian; VS Code/Linear добавляются перед обещанием поддержки.

### R2 — типографика и символы

1. Объединить существующие каталоги и сгруппировать символы; зафиксировать insert/wrap/transform contract.
2. Добавить недостающие контекстные правила с защитой технических фрагментов; правила диапазонов не должны менять URL, даты или отрицательные числа.
3. Сделать визуальный поиск, категории, recent/favorites, подписи пробелов, минимум 4–6 частых переназначаемых действий.
4. Реализовать wrap/cursor behaviour и UI copy helpers через F04.

**Готово:** idempotence/golden cases, кириллица/EN, mixed prose+code; все варианты insertion/wrap протестированы в поддерживаемых приложениях; различие дефиса, тире и минуса объяснено в UI.

### R3 — сниппеты и Composer

1. Перенести библиотеки как пользовательские данные; импортировать только выбранные записи.
2. Дать редактирование и preview; отгрузить небольшую обезличенную библиотеку UI-сниппетов.
3. Реализовать blocks/recipes/preview/export Composer и явный Prompt Buffer с очисткой.
4. App context и выбор AI-профиля пока сохраняются как данные; сетевое выполнение подключается в R6.

**Готово:** пользователь создаёт и повторно применяет собственный шаблон без правки JSON; настройки переживают restart; экспорт/импорт проверены; закрытие Composer не теряет незавершённый текст без понятного поведения.

### R4 — модули, ссылки и миграция

1. Подключить к registry минимум typography и snippets; toggles должны управлять реальными handlers/processes.
2. Панель показывает состояние зависимостей, ошибки и конфликтующие bindings; safe mode запускает основное окно.
3. Link-title сначала copy-only и честный fallback; сетевой fetch включается явно. Для fetch задать timeout/size/redirect limits и блокировать неожиданные private/local назначения.
4. Импорт старых data.json/INI через preview: конфликты skip/rename, backup и отчёт; ключи не экспортировать. Observe/Partial/Primary не должны одновременно захватывать одинаковые AHK/native команды.

**Готово:** disabled-модуль не регистрирует хоткеи и не запускает backend; сломанный модуль не мешает старту; authenticated/private URL не уходят в LLM; Cyrillic title и custom formats сохраняются.

### R5 — первая стабильная Windows-версия

1. Улучшить onboarding, help, keyboard/accessibility и layout по настоящим наблюдениям.
2. Довести CI на Windows, versioned artifacts, зависимости/лицензии, installer и publisher-signing вариант.
3. Проверить fresh install, N−1→N, uninstall, user settings и rollback; пересобрать документацию поддерживаемых систем.
4. Провести пять сессий, затем пилот 5–10 человек на 1–2 недели; исправить дефекты и оформить кейс.

**Готово:** нет открытых ошибок потери данных; 4/5 получают первый результат за 5 минут без помощи, 3/5 возвращаются в три разных дня. Это заранее выбранные ориентиры для решения, не текущие результаты. Если потребность не подтверждена — пересмотреть scope до R6. После этого выпуск Windows 1.0 с явно перечисленными функциями.

### R6 — AI text и Command Mode

1. Провайдеры через единый интерфейс, отмена/таймауты, проверка доступности модели, явные online/offline states.
2. Секреты отдельно от JSON/экспорта; пользователь видит, какой текст и какому провайдеру отправится. Замена XOR на OS credential storage.
3. AI generation/style/cleanup и translation с language chooser/глоссарием; Generate full prompt расширяет шаблон Composer в отдельный повторно используемый промпт; original всегда доступен.
4. Typed Command Mode; команда «сделать задачей» формирует черновик, а внешняя запись подключается с F37. Общая модель долгой задачи F32.

**Готово:** реальные provider payload tests с разрешённым тестовым текстом; cancel/timeout/rate limit/no-credit не выглядят как успех; fallback не меняет провайдера скрыто; экспорт не содержит ключи; повтор запроса не создаёт дублирующее действие.

### R7 — диктовка и realtime

1. Выбрать microphone/audio API; воспроизвести RU/EN latency baseline, stop/cancel и partial→final merge. Предусмотреть opt-in импорт выбранных voice-настроек из .env; секреты отдельно переносить в OS-хранилище, исходный .env в поставку не включать.
2. Push-to-talk и toggle, device picker, visible recording, silence-pause после реального измерения.
3. Подключить диктовку к Command Mode и optional cleanup; прекращение записи не означает автоматическую отправку текста куда-либо.
4. Realtime assistant отдельно: playback, interruption, stop, device release. Временный sidecar допустим только как управляемый опциональный процесс с описанной поставкой; offline core от него не зависит.

**Готово:** реальные записи на нескольких устройствах, длинная пауза не обрезает фразу, release key/cancel всегда останавливают захват, ошибка авторизации не заменяется тестовой фразой. Realtime и диктовка принимаются раздельно.

### R8 — OCR и TTS

1. OCR: выбрать источник и показать изображение перед отправкой; принять PNG/JPEG/поддерживаемый файл, дать редактируемый результат.
2. TTS: выбор доступного голоса/языка, воспроизведение/сохранение, stop и состояние задания.
3. Применить общий provider/limits/storage contract; не читать clipboard-изображения постоянно.
4. Проверить качество на RU/EN UI-текстах и отсутствие обрезки результата.

**Готово:** файл/clipboard/screenshot OCR paths дают воспроизводимый результат или объяснимую ошибку; TTS действительно воспроизводит и сохраняет аудиофайл. Провайдер и расходы видны до платного запуска.

### R9 — поиск и интеграции

1. App-search-first command palette; отдельные adapters с availability/credentials/query/open контрактами.
2. Подключать по одному: Obsidian выбранные папки, Eagle иконки/ссылки/библиотеки, Figma files, Linear tasks. Для каждого заранее определить coverage/cache/refresh.
3. Figma deeplinks/plugins, выбор браузера и opt-in link router; fallback при отсутствии desktop app.
4. Для VS Code, Notion Calendar и AI agents провести отдельный discovery: один конкретный сценарий, официальный способ доступа и no-access fallback. Создание/изменение данных требует preview результата.

**Готово:** отказ одного источника не блокирует другие; результаты открывают правильный объект; покрытие не заявляется полным без inventory; переключение Eagle library реально меняет источник; private folders исключены. Недоступный API оставляет интеграцию в planned, а не в mock-success.

### R10 — расшифровки и частный архив

1. Начать с локального файла: metadata/format validation, conversion, durable job journal, no-overwrite.
2. Выбрать регион/проект и retention; перед upload показать объект и провайдера. Async submit/poll/result/cleanup должны восстанавливаться после остановки приложения.
3. Mic+WASAPI loopback — отдельная запись на диск с контролем места; diarization и timestamps проверяются на реальном разрешённом аудио.
4. Частный каталог с work/personal context, поиском и исходным transcript; optional summaries/tasks сохранять отдельно. Audio retention/место/доступ не выбирать молча.
5. Eagle input и Markdown/Linear exports подключать только после готовности соответствующего adapter.

**Готово:** длинная запись переживает timeout/restart; временный объект удалён либо пользователю показан cleanup debt; original transcript не подменяется итогом; архив не попадает в public package, внешний tracker или генерацию контента автоматически.

### R11 — изображения и видео

1. Capability discovery: реальные модели, размеры, references, limits и тарифы, без hardcoded устаревшего каталога.
2. Image workflow: prompt/Composer → параметры → явный запуск → preview → выбранная output folder.
3. Video workflow: очередь → job ID → polling/backoff → состояние → download; interruption/recovery без повторной оплаты.
4. Хранить provenance результата, выбранные параметры и источник reference; bulk jobs имеют лимит.

**Готово:** хотя бы один реальный image и один video job на согласованном бюджете, fail/cancel/restart сценарии проверены; технически невозможная отмена отражается честно; готовый результат сохранён до уведомления об успехе.

### R12 — быстрые меню и темы

1. Cheatsheet активного приложения строить из версионированных проверенных данных.
2. Radial menu одного уровня: flick с тестом на ошибочные жесты; click/keyboard fallback; отдельный второй шаг для дополнительных опций.
3. Общие design tokens для modern/classic/retro/glass; без ухудшения контраста и скорости.
4. Проверить малые экраны, high DPI, reduced motion и прозрачность; defaults выбирать по наблюдениям.

**Готово:** меню работает с обычной мышью/клавиатурой, не перехватывает некорректные жесты; все темы читаемы и функционально эквивалентны. Визуальные варианты не блокируют R5.

### R13 — обновления и сопровождение

1. Stable/preview channels; release notes и совместимость config.
2. Подписанный update manifest/артефакты, проверка версии и источника; opt-in updater с rollback.
3. WinGet/Store только после проверки требований и права на поддерживаемый канал; не обещать автоматическую модерацию.
4. Поддержка: issue template, redacted diagnostics, политика поддерживаемых версий, понятное удаление. Согласованные объявления и portfolio case — отдельные публикации.

**Готово:** corrupted/tampered update отклоняется, N−1→N не теряет данные, failure оставляет предыдущую версию; release assets проверяются повторным скачиванием.

### R14 — Linux/macOS

1. За 16–24 ч spike на ОС проверить permissions, hotkey/capture/clipboard, audio и упаковку.
2. Решить: отдельный shell с общим core либо обоснованная смена UI-стека; WPF UI напрямую не переносится.
3. Установить feature parity matrix и ограничения ОС; перепроверить all-platform cost.
4. Собрать и принять отдельный signed/notarized где требуется пакет на настоящих устройствах.

**Готово:** самостоятельный установочный сценарий и основные функции проверены на каждой объявленной ОС. 160–280 ч — гипотеза для первичного переноса; полный parity после spike может потребовать больше.

## Объём и календарь

- До стабильного offline Windows 1.0, R1–R5: **160–248 ч**, с резервом 25% — **200–310 ч**, ориентир **10–16 недель** при 20 ч/нед.
- Все Windows-направления R1–R13: **656–1064 ч**, с резервом 25% — **820–1330 ч**, или примерно **41–67 рабочих недель** при 20 ч/нед.
- Вместе с предварительным Linux/macOS R14: **816–1344 ч**, с резервом — **1020–1680 ч**. Это портфель функций, а не объём первой версии.
- Эти суммы не складываются друг с другом: Windows 1.0 входит в Windows roadmap, Windows входит в общий. R0 и уже выполненная работа не пересчитываются.
- Каждые 2–3 завершённых модуля — пересмотр оставшихся оценок и потребности. Параллельная работа сокращает календарь только у независимых пакетов; приёмка, интеграция и поддержка остаются.

## Следующий пакет: 3–7 проверяемых задач

1. Реальная clean-Windows/hotkey/tray/clipboard матрица текущего preview.
2. Command context и транзакции capture/copy/paste с cancel/focus/sequence.
3. Объединённый typography catalog и visual symbol picker.
4. Wrap selection и недостающие RU/EN правила с регрессиями.
5. Сниппеты: собственные записи и import/export.
6. Пять пользовательских сессий; факты отдельно от интерпретаций.

Далее R3/R4: Composer/Buffer и module lifecycle. Разработку облачных функций начинать после проверки offline-сценария, а не считать их отсутствием препятствием к раздаче текущего preview.

## Нерешённые вопросы и порядок решения

| Вопрос | Когда решить | Предлагаемый способ |
|---|---|---|
| Нужна ли авто-вставка в конкретное приложение | Перед включением F04 | Реальная проверка, copy-only default |
| Что включать в стартовую библиотеку | R2/R3 | Baseline пяти дизайнеров, собственные/разрешённые материалы |
| Какие провайдеры/модели и лимит затрат | Перед первым платным API тестом | Актуальные official docs + доступность аккаунта + согласованный бюджет |
| Что хранят история/архив/Buffer | До persistent storage соответствующего модуля | Явные defaults, срок/лимит/удаление, отдельный export |
| Какие действия поддерживают Notion Calendar/VS Code/AI agents | Начало соответствующего adapter | 1 сценарий и documented API/deeplink, затем acceptance |
| Нужны ли все темы и обе дополнительные ОС | После пилота и измерения спроса | Отдельный spike и пересчёт стоимости поддержки |

## Технические основания, проверенные 05.09.2026

Настройки приложения и секреты нужно хранить раздельно. Для Windows рассматриваются Credential Manager/DPAPI; публичный экспорт ключи не переносит. [Microsoft: Handling Passwords](https://learn.microsoft.com/en-us/windows/win32/secbp/handling-passwords).

Для будущих OCR/audio/media существуют официальные API, но это не доказательство интеграции DesignOps: [Vision OCR](https://aistudio.yandex.ru/en/docs/vision/concepts/ocr/), [SpeechKit async API v3](https://aistudio.yandex.ru/ru/docs/speechkit/stt/api/transcribation-api-v3), [OpenRouter multimodal](https://openrouter.ai/docs/guides/overview/multimodal/overview). Регион, модель, доступность и тариф перепроверяются на этапе модуля.

Видео требует отдельного асинхронного job workflow; поэтому очередь и recovery стоят перед генератором. [OpenRouter video generation](https://openrouter.ai/docs/guides/overview/multimodal/video-generation).

Первый preview распространяется через versioned GitHub prerelease, отдельно от стабильного выпуска. [GitHub release management](https://docs.github.com/en/repositories/releasing-projects-on-github/managing-releases-in-a-repository).
