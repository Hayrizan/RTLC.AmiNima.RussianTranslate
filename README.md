# RTLC.AmiNima.RussianTranslate

Русификатор полной Steam-версии **Am I Nima 1.0.8** для Windows x64. Перевод и адаптация — RTLC TEAM. Плагин работает через BepInEx 5.

## Установка

Распакуйте готовый архив с BepInEx в папку с `Am I Nima.exe`. Если русификатор уже установлен, сначала перенесите его прежнюю папку за пределы игры. Запустите игру через Steam и при необходимости выберите «Русский» в настройках языка.

При ручной установке разместите `RTLC.AmINima.RussianTranslation.dll` и `rtlc.bundle` в `BepInEx/plugins/RTLC.AmINima.RussianTranslation/`. Журнал запуска находится в `BepInEx/LogOutput.log`.

## Структура

- `src/` — плагин BepInEx и адаптация интерфейса.
- `localization/` — словари, таблицы, текстуры и субтитры к оригинальным роликам.
- `tools/` — сборщик бандла и проверки Ink, диалогов и сохранений.

## Сборка

Установите .NET SDK, Am I Nima и BepInEx 5 для Windows x64. DLL Unity и BepInEx берутся из локальной установки.

```powershell
dotnet build src/RTLC.AmINima.RussianTranslation -c Release "-p:GameManagedPath=D:\Games\Am I Nima\Am I Nima_Data\Managed" "-p:BepInExCore=D:\Games\Am I Nima\BepInEx\core"
```

Для бандла создайте отдельный проект Unity 2022.3.62f2. Скопируйте `tools/BuildRTLCBundle.cs` в `Assets/Editor/` и подготовьте ресурсы:

| Источник | Путь в Unity |
|---|---|
| `localization/Textures/` | `Assets/Textures/` |
| `localization/translations.txt` | `Assets/Text/translations.txt` |
| `localization/Text/` | `Assets/RTLCData/text/` |
| `localization/Tables/*.tsv` | `Assets/RTLCData/tables/*.tsv.bytes` |
| `localization/DreamSubtitles.ru.tsv` | `Assets/RTLCData/DreamSubtitles.ru.tsv.bytes` |
| Локальные шрифты с кириллицей | `Assets/RTLCData/fonts/`, добавьте `.bytes` после `.ttf` или `.otf` |

Шрифты для сопоставления по имени: DMSerifDisplay-Regular.ttf, MontserratBold-p781R.otf, MontserratRegular-RpK6l.otf, Nima.ttf, orange kid.ttf, SimSun.ttf и ZenKakuGothicNew-Regular.ttf. Файлы шрифтов берутся из вашей локальной рабочей копии.

Запустите Unity с параметром `-executeMethod BuildRTLCBundle.Run`. Результат — `RTLCOutput/rtlc.bundle`.

## Проверки

Сборка проверена с установленной Steam-версией. В игре проверены запуск, загрузка сохранения, осмотр предметов и возврат через меню паузы. Переход после смерти Нимы пока не подтверждён прохождением в Unity.

[Версия для демо](https://github.com/Hayrizan/RTLC.AmiNima.RussianTranslate.Demo) · [RTLC TEAM](https://t.me/RTLC_Team)
