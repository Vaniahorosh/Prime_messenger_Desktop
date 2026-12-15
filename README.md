<div align="center">
  <img src="desktop/PrimeDesktop/Assets/prime_logo.png" alt="Prime Desktop Logo" width="104" />
  <h1>Prime Desktop</h1>
  <p><strong>Всегда будь в прайме — теперь и на Windows 10/11</strong></p>
  <p>Нативный P2P-клиент для прямого общения с телефонами Android и ПК по Bluetooth RFCOMM и локальной сети без серверов и интернета</p>

  <p>
    <a href="https://vaniahorosh.github.io/Prime_messenger/?platform=desktop"><strong>🌐 Перейти на сайт для ПК — обзор и установка в 1 клик</strong></a>
  </p>
  <p>
    <a href="https://vaniahorosh.github.io/Prime_messenger/?platform=android">📱 Версия для Android</a>
    ·
    <a href="https://github.com/Vaniahorosh/Prime_messenger_Desktop/releases/latest">📦 Последний релиз (v0.4 Desk)</a>
    ·
    <a href="PROTOCOL.md">📡 Спецификация протокола</a>
  </p>
</div>

---

## Простая установка и информация на сайте

Самый быстрый и удобный способ узнать о возможностях ПК-версии, посмотреть интерфейс и скачать нужный файл — **[открыть официальный сайт Prime Messenger (раздел для ПК)](https://vaniahorosh.github.io/Prime_messenger/?platform=desktop)**:

1. Откройте **[сайт Prime Desktop](https://vaniahorosh.github.io/Prime_messenger/?platform=desktop)** — версия `v0.4-desk` и ссылки загрузки подставляются автоматически.
2. Нажмите **«Скачать установщик»** (`PrimeSetup.exe` — сам создаст ярлыки на Рабочем столе и в меню «Пуск») или выберите **«Портативная версия»** (`PrimeDesktop.exe` — работает из любой папки без установки).
3. Если нужен клиент для телефона — переключитесь на вкладку **Android** прямо в шапке сайта.

<details>
<summary>Прямые ссылки на загрузку с GitHub (если удобнее без перехода на сайт)</summary>

| Формат | Файл | Описание |
| :--- | :--- | :--- |
| **Установщик** (рекомендуется) | [**PrimeSetup.exe**](https://github.com/Vaniahorosh/Prime_messenger_Desktop/releases/latest/download/PrimeSetup.exe) | Мастер установки для Windows x64 с автосозданием ярлыков на Рабочем столе и в меню «Пуск» |
| **Портативная сборка** | [**PrimeDesktop.exe**](https://github.com/Vaniahorosh/Prime_messenger_Desktop/releases/latest/download/PrimeDesktop.exe) | Единый автономный исполняемый файл без установки и прав администратора |

</details>

---

## Что нового в v0.4 Desk

- **Дизайн Mobile Slate и формы M3E:** палитры Dark (`#0F172A` / `#1E293B`) и Light (`#F8FAFC` / `#FFFFFF`), единая обновлённая иконка приложения, правая панель профиля в стиле Cover-Behind (`@username`, статус «О себе», `PeerId`) и поддержка фигурных рамок аватаров M3E с настраиваемым скруглением.
- **Обновлённые настройки с live-предпросмотром:** группированные карточки, плавные анимации, адаптивная компактная панель при узком окне и живые превью внешнего вида, обоев чата и браузера прямо в настройках.
- **Удобство чатов и синхронизация с Android:** фильтры (`Все`, `Онлайн`, `Непроч.`, `Архив`), закрепление диалогов и сообщений, поиск по чату (`Ctrl+F`), пересылка, интерактивные чек-листы, плавающий аудио мини-плеер и drag-and-drop оверлей для файлов.
- **Безопасность и скорость Rust-ядра:** в `prime_native.dll` (`1.2.0-rust-native`) генерация nonce для `AES-256-GCM` переведена на системный CSPRNG (`getrandom`), исправлен UTF-8 маршалинг кириллицы, а включение `PublishReadyToRun` + `TieredPGO` и фоновой инициализации ускорило запуск клиента.

---

## Принцип работы и архитектура

Prime Desktop работает как локальный узел (`peer`) и связывается напрямую с Android-приложением **Prime Messenger** и другими ПК поблизости:

- **Bluetooth RFCOMM:** прямое соединение через последовательный профиль (UUID `fa87c0d0-afac-11de-8a39-0800200c9a66`).
- **Локальная сеть LAN:** автоматический поиск пиров по UDP (порт `8988`) и обмен данными по TCP (порт `8989`).
- **Гибридное ядро `C# WPF (.NET 8)` + `Rust (prime_native.dll)`:** интерфейс с матовым стеклом, вкладками WebView2-браузера, фоторедактором и аудиоплеером в C#, а криптография `AES-256-GCM`, хэширование `Blake3`/`SHA-256`, кадрирование пакетов и маскирование аппаратных адресов — в нативной библиотеке на Rust (с управляемым fallback-резервом).

---

## Сборка из исходников

### Требования
- Windows 10 (19041+) или Windows 11 x64
- .NET 8.0 SDK
- Rust (`stable-x86_64-pc-windows-gnu`, опционально для пересборки `prime_native.dll`)

### Сборка релиза (Portable + Installer)
```cmd
cd desktop
build.bat
```
Скрипт скомпилирует `prime_native.dll`, соберёт портативную сборку в `desktop/bin/Portable/PrimeDesktop.exe` и установщик в `desktop/bin/Installer/PrimeSetup.exe`.

### Запуск в режиме разработки
```cmd
cd desktop\PrimeDesktop
dotnet run
```
