# QuickConvert

Конвертер файлов для Windows, который живёт в трее. Выделите файл в Проводнике,
нажмите **Ctrl + Shift + C** и выберите формат. Готовый файл появится рядом
с исходным. Файлы никуда не отправляются: всё происходит на вашем компьютере.

<img src="docs/popup.png" width="180" alt="Окно выбора формата"> <img src="docs/progress.png" width="180" alt="Ход конвертации">

## Установка

1. Откройте [последнюю версию](../../releases/latest) и скачайте файл
   `QuickConvert-…-win-x64.zip`.
2. Распакуйте архив целиком, например в `Документы\QuickConvert`.
   Папка `Converters` должна остаться рядом с программой.
3. Запустите `QuickConvert.exe`. Окна не будет: значок появится возле часов.

Нужна 64-разрядная Windows 10 или 11. Больше ничего ставить не надо.

У программы нет платной цифровой подписи, поэтому при первом запуске Windows
может показать предупреждение SmartScreen. Если архив скачан с этой страницы,
нажмите «Подробнее» → «Выполнить в любом случае».

## Как пользоваться

- **Ctrl + Shift + C** в Проводнике или на рабочем столе открывает список форматов.
  В других программах это сочетание работает как обычно.
- Можно выделить несколько файлов сразу: будут предложены общие для них форматы.
- **Двойной щелчок по значку** в трее открывает выбор файлов.
- Правый щелчок по значку: запуск вместе с Windows и выход.
- Существующие файлы не перезаписываются: новый получит имя вида `фото (2).png`.

## Форматы

| Из | В |
| --- | --- |
| DOCX, DOC, RTF, ODT, XLSX, XLS, PPTX, PPT | PDF |
| PNG | PDF, JPEG, WEBP |
| JPG, JPEG, JFIF | PDF, PNG, WEBP |
| WEBP | PDF, PNG, JPEG |
| HEIC, HEIF, AVIF, BMP, GIF, TIFF | PDF, JPEG, PNG, WEBP |
| MP4 | MP3, WAV |
| MKV, MOV, AVI, WEBM, M4V, WMV, FLV, TS, MTS, MPG, MPEG, 3GP | MP4, MP3, WAV |
| MP3 | WAV, M4A, OGG |
| WAV, AIFF | MP3, FLAC, M4A, OGG |
| FLAC | MP3, WAV, M4A, OGG |
| M4A | MP3, WAV, OGG |
| OGG, OGA | MP3, WAV, M4A |
| AAC, OPUS, WMA | MP3, WAV, M4A, OGG |

Что стоит знать:

- **Документы** точнее всего преобразуются, если установлен Microsoft Office.
  Без него DOCX, XLSX и PPTX тоже работают, но с упрощённым оформлением,
  а для DOC, RTF, ODT, XLS и PPT Office обязателен.
- Из GIF берётся первый кадр. Анимированный WEBP не поддерживается.
- Многостраничный TIFF целиком сохраняется только в PDF, в остальных форматах
  останется первая страница.

## Сборка

Нужен [.NET SDK 10](https://dotnet.microsoft.com/download). Положите `ffmpeg.exe`
([сборка essentials](https://www.gyan.dev/ffmpeg/builds/)) в папку `Converters`:
в репозиторий он не входит из-за размера. Затем:

```powershell
powershell -ExecutionPolicy Bypass -File build-release.ps1
```

Архив появится в папке `dist`. Чтобы выпустить версию на GitHub, поменяйте
`Version` в `QuickConvert.csproj`, обновите `docs/release-notes.md` и отправьте метку
с тем же номером, например `v1.3.0`: архив соберётся и опубликуется сам.

Чтобы добавить формат, допишите строку
в [ConversionCatalog.cs](Services/ConversionCatalog.cs): кнопки создаются
по этой таблице.

## Лицензии компонентов

Программа использует FFmpeg (GPL-3.0) и библиотеки с открытым кодом, список
в [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
