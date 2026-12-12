# ClipDrop

[![Windows CI](https://github.com/NasaatR/ClipDrop/actions/workflows/windows.yml/badge.svg)](https://github.com/NasaatR/ClipDrop/actions/workflows/windows.yml)
[![Release](https://img.shields.io/badge/source-v4.6%20Preview-111111)](https://github.com/NasaatR/ClipDrop/releases)
![Platform](https://img.shields.io/badge/.NET%2010-Windows%20x64-242424)
![Companion](https://img.shields.io/badge/Chrome-MV3-333333)
[![License: MIT](https://img.shields.io/badge/license-MIT-444444)](LICENSE)

Быстрая локальная полка поверх окон Windows для файлов, картинок, текста, ссылок и загрузок Chrome. Собирай материалы, переключайся между программами и вставляй или перетаскивай куда нужно — без аккаунтов, облака и телеметрии. Made by Nasaat.

[English](README.md) · [Заметки о релизе](docs/RELEASE.md) · [История релизов](docs/HISTORY.ru.md) · [Changelog](CHANGELOG.md)

## Установка и быстрый старт

- **4.6 Preview для Windows x64** · Запусти `ClipDrop_v4.6_windows-x64_setup.exe` из архива. [Опубликованные версии](https://github.com/NasaatR/ClipDrop/releases) доступны отдельно.
- **Обновление:** закрой ClipDrop через трей и запусти установщик поверх текущей папки — клипы, панели, настройки и иконки сохранятся.
- **Как работать:** нажми **Save** (или перетащи объект на док), чтобы сохранить из буфера. Клик по карточке вставляет в предыдущее окно, перетаскивание копирует файл/текст. Одноразовые клипы после переноса уходят в **Trash** (`Ctrl+Z` возвращает); нажми **пин** в углу (`Ctrl+K`), чтобы оставить клип навсегда.

## Основные возможности

- **Плавающий док и сохранённые панели:** сворачиваемая капсула Save (`20%` прозрачности в покое, клики сквозь пустую область), стопки клипов (**Clip Stacks**), отдельные окна для сохранённых панелей, поддержка нескольких мониторов и вызов встряхиванием (**Shake to show**).
- **Library и история с клавиатуры:** мгновенный поиск с кнопкой очистки `×` и счётчиком `найдено / всего` (`Down` сразу переводит фокус в список), быстрая вставка `Ctrl+1`–`Ctrl+9` (включая ввод в поиске), переключение вкладок `Alt+1`–`Alt+4`, `Ctrl+K` (хранить после вставки), `Ctrl+P` (прикрепить на док), `Ctrl+Shift+N` (сохранить выделение как панель), `Ctrl+Shift+F` и кнопка **To Figma** для изображений, `Ctrl+Shift+C` (текст/пути), перенос фильтров до `320 px`, чекбоксы + **Drag N**, умное сокращение имён, миниатюры видео со встроенным плеером и **Auto-save clipboard**.
- **Расширение Chrome (MV3) и панель Downloads:** отслеживает завершённые загрузки из папок на дисках с буквой в пути (до 200 записей на профиль через локальный native host, без доступа к страницам, истории и cookie). В окне расширения: переключатель `Share`, до 25 недавних файлов с раскладко-независимым поиском `/` и `Ctrl+F` (работает и на русской раскладке), навигацией `Arrow`/`Home`/`End`, копированием пути (`Enter` / `Ctrl+C`), открытием папки (`Shift+Enter`), интервалом (`1m / 5m / 15m / Off`), ползунком + точным вводом со сбросом двойным кликом, поддержкой High Contrast (`forced-colors`) и переносом снимков настроек. В окне Windows Downloads работают те же клавиши (`Ctrl+A`, `Ctrl+Shift+C`, `Shift+Enter`).
- **ShareX и Figma:** приём скриншотов из папки ShareX или через Action (`--import-sharex`), захват PNG из Figma Desktop кнопкой **Save** и пакетная отправка до 20 изображений (`Ctrl+Shift+F` или **To Figma** через [Send to Figma 1.3.1+](https://github.com/NasaatR/Send_to_Figma)).
- **Монохромный интерфейс и диагностика.** Темы Graphite, Paper и Midnight используют равные значения R, G и B. Интерфейс показывает цвета импортированных стилей, системные значки и пользовательские PNG в оттенках серого. Исходные цвета сохраняются для экспорта. Для 28 действий предусмотрены контурные значки и ещё два варианта для Save и Downloads. В `Settings → App` можно скопировать или экспортировать обезличенный отчёт.

## Настройки, снимки конфигурации и горячие клавиши

- **Удобные элементы управления:** сегментные переключатели с навигацией стрелками (`Tab` останавливается один раз на группе), ползунки с точным числовым вводом (принимает значения шире шкалы ползунка), **двойной клик по ползунку** сбрасывает параметр к умолчанию, а цвет можно задавать в **HEX**, **RGB** и **HSL** как в строке, так и в палитре.
- **Поиск (`Ctrl+F`) и сохранение (`Ctrl+S`):** быстрый переход к любому параметру (RU/EN слова, фильтр `modified` / `изменено` и кликабельный индикатор **`N modified`** прямо в строке поиска); `Ctrl+S` фиксирует введённые значения и сохраняет настройки.

В окне Settings вне текстовых полей нажми `Ctrl+Shift+C`, чтобы скопировать переносимые настройки, или `Ctrl+Shift+V`, чтобы проверить снимок из буфера. В `Export & Import` кнопка `Import settings…` открывает файл JSON. После применения доступна отмена до следующего изменения настроек или закрытия окна. Клавиши работают в русской и английской раскладках.

У расширения Chrome свой формат снимка. `Ctrl+Shift+C` копирует настройки профиля, а `Ctrl+Shift+V` открывает форму проверки JSON. Внутри строки загрузки `Ctrl+Shift+C` копирует путь. При выборе `Off` отключается таймер, события загрузки продолжают обновлять список. Выключи `Share`, чтобы остановить передачу. Если хост недоступен, подключи его и нажми `Sync now`, чтобы очистить список на компьютере.

| Снимок настроек | Где | Копирование / экспорт | Вставка и установка по умолчанию |
| --- | --- | --- | --- |
| **Оформление (паки)** | `Settings → Appearance` | `Copy appearance` / `Export file…` (`ClipDrop.Appearance` + PNG иконки) | `Paste appearance`, `Import file…`, `Use as my default` или **`Paste & set default`** в один клик с `Undo appearance change` |
| **Портативные настройки** | `Settings → Export & Import` | `Copy settings` (`ClipDrop.SettingsDefaults`) | `Paste settings` показывает изменения и предлагает объединить или заменить стили. До 20 пресетов. `Paste & set default` также сохраняет личный стиль по умолчанию. |
| **Полный бэкап** | `Settings → Export & Import` | `Copy full backup` / `Export settings…` / `Create backup` (`.clipdrop.zip`) | `Import settings…` (diff, выбор объединения стилей и `Undo import`), `Reset all settings…` или выборочное восстановление из `.clipdrop.zip` |
| **Расширение Chrome** | `Preferences & snapshots` | `Copy settings` (`ClipDrop.ChromeCompanion`) | `Import settings` показывает изменения перед применением. `Paste settings` применяет проверенный снимок из буфера сразу. `Paste & set default` также обновляет настройки профиля по умолчанию. |

## Горячие клавиши

| Клавиша | Действие |
| --- | --- |
| `Ctrl+Alt+Space` / `Ctrl+Alt+L` | Показать / скрыть док на экране активного окна · открыть Library |
| `Alt+1`–`Alt+4` | Переключить вкладку Library (`All` / `Pinned` / `History` / `Trash`) |
| `Ctrl+1`–`Ctrl+9` | Быстрая вставка верхнего подходящего клипа из Library |
| `Ctrl+K` / `Ctrl+P` | Хранить после вставки / прикрепить или снять с дока |
| `Ctrl+Shift+N` / `Ctrl+Shift+F` | Сохранить выделение как панель / отправить картинки в Figma |
| `Ctrl+V` / `Ctrl+C` / `Ctrl+Shift+C` | Сохранить буфер · копировать выделенное · копировать текст или пути |
| `Ctrl+O` / `Ctrl+F` / `Ctrl+S` | Добавить файлы · поиск (`Find settings`) · применить и сохранить настройки |
| `Enter` / `Space` / `F2` | Вставить (или вернуть из корзины) · предпросмотр · переименовать/группа |
| `Delete` / `Ctrl+Z` / `Escape` | В корзину · отменить удаление · очистить поиск / сбросить ввод / скрыть |
| Downloads (`Shift+Enter` / `Ctrl+Shift+C`) | Открыть папку · копировать пути. `Ctrl+A` выделяет всё в окне Downloads приложения. |

## Изменения в 4.6 Preview

- Хост проверяет кодировку UTF-8 и подтверждает сохранённую ревизию. При занятом хосте расширение повторяет отправку и показывает статус. Передача доменов по умолчанию выключена.
- В **Settings → Naming & Routing** задай папку и шаблон `{domain}_{date}_{name}`. Включи копирование и разреши передачу доменов в расширении Chrome. Новые изображения с выбранного сайта попадут в папку с исходным расширением. Оригиналы останутся на месте.
- Настройки захвата, горячих клавиш и снимков сгруппированы в **Capture**, **Hotkeys** и **Export & Import**. Перед импортом можно сравнить изменения и выбрать **Merge** или **Replace**. Переносимый снимок сохраняет локальные папки, мониторы и правила. Полный экспорт может содержать пути и домены.
- В Library **Ctrl+,** открывает настройки, **Ctrl+Shift+P** — предпросмотр, **Alt+Right** — действия строки. Цвет выделяет форматы, назначения и статусы. Превью сохраняют исходные цвета.

### Обновление расширения Chrome

Собери ZIP одной командой `python -B scripts/package-chrome.py` или `.\scripts\package.ps1 -ChromeOnly`. Для этой сборки достаточно Python 3. Архив и контрольная сумма SHA-256 появятся в `artifacts/release`. Для повторной локальной сборки укажи новый каталог через `--output`.

При первом подключении выбери в ClipDrop **Settings → Downloads → Connect Chrome**. Распакуй ZIP и загрузи вложенную папку `chrome` через **Load unpacked** на `chrome://extensions`. Для обновления скопируй содержимое папки `chrome` в ранее подключённую папку, нажми **Reload**, затем **Sync now**. Удалять расширение не нужно. [Инструкция и результаты проверок](ASTRA_CHANGES.md).

## Сборка и проверки

На Windows с **.NET 10 SDK**, **Node.js 22+** и **Python 3**:

```powershell
node --test tests/browser/downloads.test.mjs
python -B -m unittest discover -s tests -p test_packaging.py -v
dotnet run --project tests/ClipDrop.Core.Tests -c Release
dotnet run --project tests/ClipDrop.Windows.Tests -c Release -- --round2-only artifacts/qa
dotnet run --project tests/ClipDrop.Windows.Tests -c Release -- --ui-audit-only artifacts/qa
dotnet run --project tests/ClipDrop.Windows.Tests -c Release -- artifacts/qa
dotnet run --project src/ClipDrop.Windows
```

На заблокированной сессии Windows используй `--ui-audit-only` (`CopyFromScreen` требует активный рабочий стол). Локальная portable-сборка: `python -B scripts/package-portable.py`. Полная CI-проверка (включая NSIS-установщик и Chrome for Testing) выполняется в [GitHub Actions](https://github.com/NasaatR/ClipDrop/actions).

Режим `--round2-only` проверяет Library, анимации и цвета на Windows без эмуляции ввода и обращения к реальному буферу обмена. После сборки установщика запусти `scripts/test-browser-host.ps1` в Windows PowerShell 5.1 и PowerShell 7.

## Документация и лицензия

- [Заметки о релизе (4.6 Preview)](docs/RELEASE.md) · [Подробная история релизов](docs/HISTORY.ru.md) · [Changelog](CHANGELOG.md) · [План развития](docs/ROADMAP.md)
- [Настройка ShareX](docs/SHAREX.md) · [Бэкап и восстановление](docs/BACKUP_RESTORE.md) · [Политика версий](docs/VERSIONING.md)
- Папка данных: `%LOCALAPPDATA%\NasaatR\ClipDrop` (схема 15, автоматические резервные копии при миграции)
- Лицензия: **MIT** · Репозиторий: <https://github.com/NasaatR/ClipDrop>
