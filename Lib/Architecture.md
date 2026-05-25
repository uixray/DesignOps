DesignOps Assistant: Architecture Review

🏗️ Архитектурный паттерн

Приложение построено по гибридному паттерну Monolithic Kernel with Micro-Service Worker.

Компоненты системы

Frontend (Controller & View):

DesignOps.ahk: Главный цикл событий. Перехватывает глобальные хоткеи (Keyboard Hook) и маршрутизирует их.

GUI.ahk: Класс SettingsWindow. Реализует паттерн MVC View. Отвечает только за отрисовку настроек и валидацию ввода пользователя. Использует WinAPI (dwmapi, uxtheme) для создания современного "безрамочного" интерфейса (Mica/Acrylic).

Backend (Logic & Orchestration):

Runtime.ahk: Ядро бизнес-логики.

Context Engine: Определяет активное окно (WinActive) и выбирает соответствующий системный промпт.

Worker Manager: Управляет жизненным циклом фонового процесса AI. Использует Stdin/Stdout для асинхронного общения, предотвращая зависание UI.

Clipboard Manager: Реализует транзакционную модель работы с буфером обмена (Backup -> Set -> Paste -> Restore) с защитой от гонки (Sleep/ClipWait).

Data Layer (Model):

Config.ahk: Абстракция над файловой системой.

Hybrid Storage: Технические настройки хранятся в INI (быстро, просто), пользовательский контент — в JSON (структура, многострочность).

Security: API-ключи шифруются простым XOR-алгоритмом перед записью на диск.

Safety: Реализован механизм Atomic Save (запись во временный файл -> переименование) для защиты от потери данных при сбоях.

Worker Service:

AI_Runner_Logic.ahk: Изолированный скрипт. Запускается как дочерний процесс. Отвечает за HTTP-запросы (WinHttp) и парсинг JSON ответов.

🔄 Поток данных (Data Flow: AI Request)

Trigger: Пользователь нажимает Alt+J в Figma.

Capture: Runtime копирует выделенный текст.

Context: Runtime определяет, что активно окно Figma.exe, и добавляет инструкцию "Be concise".

Routing: Config определяет активный профиль AI (например, YandexGPT).

Dispatch: Runtime отправляет JSON-запрос в Stdin процесса-воркера.

Processing (Async): Воркер делает HTTP-запрос к API. Основной скрипт в это время не висит, а отображает анимацию загрузки.

Response: Воркер пишет ответ в Stdout.

Streaming UI: Runtime читает ответ и симулирует "печать" текста в окне Spotlight.

Delivery: Текст вставляется в Figma через буфер обмена.

🔮 Точки роста (Future Roadmap)

Vision (v20): Добавление GDI+ для захвата скриншотов и отправки в Vision-модели.

Webview UI (v21): Замена нативного GUI на HTML/CSS (через WebView2) для создания еще более сложных интерфейсов.

Plugin System: Возможность подключать внешние .ahk скрипты как плагины.

Verdict: Stable, Scalable, Production Ready.
