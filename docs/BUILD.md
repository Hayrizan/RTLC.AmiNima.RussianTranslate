# Сборка для разработчиков

Нужны Windows, установленная Steam-версия Am I Nima 1.0.24 (27469930), BepInEx 5 и .NET SDK. Публичный репозиторий не включает оригинальные DLL игры, исторические QA-архивы и полный Unity-проект.

## Извлечь проверенный видео-бандл

Скачайте ZIP 2.1.13, проверьте SHA-256 по `release-2.1.13.json` и распакуйте в отдельный каталог. В PowerShell укажите путь к поставляемой DLL русификатора и целевой файл:

```powershell
.\tools\Extract-EmbeddedVideoBundle.ps1 -Dll "D:\RTLC-2.1.13\BepInEx\plugins\RTLC.AmINima.RussianTranslation\RTLC.AmINima.RussianTranslation.dll" -Out "D:\RTLC-2.1.13\rtlc-video.bundle"
dotnet build src/RTLC.AmINima.RussianTranslation -c Release "-p:GameManagedPath=D:\Games\Am I Nima\Am I Nima_Data\Managed" "-p:BepInExCore=D:\Games\Am I Nima\BepInEx\core" "-p:RTLCVideoBundle=D:\RTLC-2.1.13\rtlc-video.bundle"
```

Для собственного ZIP рядом с DLL нужны `rtlc.bundle` и `rtlc-approved-textures.pack` из релиза; встроенный видео-бандл извне при запуске не нужен. Ресурсы рисунков, Cask, сцен и алиасов встроены в DLL и находятся в `localization/`.

## Подготовка локализованных ресурсов

- Для видео можно создать отдельный Unity 2022.3.62f3 проект, положить четыре WebM в `Assets/Video` и `tools/BuildRTLCVideoBundle.cs` в `Assets/Editor`, выполнить `-executeMethod BuildRTLCVideoBundle.Run`; результат `RTLCOutput/rtlc-video.bundle`. Скрипт отключает перекодирование видеороликов.
- Для 89 кадров концовок `tools/Build-ApprovedEndingsPack.py --game <папка игры> --out <новый каталог>` собирает пакет против установленной игры. Для Cask, рисунков и сцен есть отдельные `Build-Approved*.py` с пинами SHA. Нужны Python 3.12, UnityPy, Pillow, numpy, texture2ddecoder, etcpak.
- `tools/Build-EmbeddedVideoPlugin.py` и отдельные QA-скрипты сохраняют исторический процесс сборки с проверенными артефактами RC1. Они не предназначены для запуска из чистого клона без этих локальных артефактов. Для общего случая используйте команду `dotnet build` выше.

Не заменяйте поставляемые DLL и пакеты без проверки совместимости и резервной копии. BepInEx, игра и пользовательские сохранения в репозиторий не входят.
