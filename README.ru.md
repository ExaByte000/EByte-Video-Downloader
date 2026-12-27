# EByte Video Downloader

[English](README.md)

Бесплатная программа для Windows с открытым исходным кодом: скачивает видео и аудио с YouTube и других сайтов.
Это графический интерфейс для [yt-dlp](https://github.com/yt-dlp/yt-dlp).

## Возможности
- Одна или несколько ссылок сразу, плейлисты и каналы, выбор элементов плейлиста
- Видео: MP4, MKV, MOV, WebM, AVI. Аудио: MP3, M4A (AAC), FLAC, WAV, OGG (Vorbis), Opus
- Конкретные форматы и разрешения для одного видео, выбор аудиодорожки у дублированных видео
- Очередь загрузок с историей
- Вход в YouTube для видео, которые без него не скачиваются (по желанию)
- Русский и английский интерфейс, обновления из релизов GitHub

## Установка
1. Скачайте `EByte.VideoDownloader-win-Setup.exe` из [последнего релиза](https://github.com/ExaByte000/EByte-Video-Downloader/releases/latest).
2. Запустите. Программа не подписана, поэтому Windows SmartScreen может предупредить: нажмите **Подробнее → Выполнить в любом случае**.

Нужна 64-разрядная Windows 10 (2004 или новее) или Windows 11. Всё остальное уже внутри.
Для входа в YouTube нужен Microsoft Edge WebView2 Runtime — в актуальной Windows он есть.

## Конфиденциальность
- В программе нет телеметрии и своего сервера. Она обращается к сайтам, с которых вы качаете, и к GitHub для проверки обновлений (отключается в меню).
- Окно входа — браузер в режиме инкогнито, открывающий только Google и YouTube. Сохраняются лишь куки `youtube.com`, зашифрованные Windows DPAPI под вашей учётной записью. На время загрузки для yt-dlp создаётся временная расшифрованная копия, после загрузки она удаляется.
- Ссылки, названия и папки хранятся локально в истории загрузок и логах.

## Сборка из исходников
1. Установите [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).
2. Положите yt-dlp, FFmpeg и Deno в `third_party`, как описано в [third_party/README.md](third_party/README.md).
3. Выполните `dotnet test EByteVideoDownloader.sln`, затем `dotnet run --project src/EByteVideoDownloader`.
4. Установщик: `.\build\release.ps1 -Version 1.0.0`.

## Ответственность
Скачивайте только то, на что у вас есть право, и соблюдайте правила сайта.

## Поддержка
[Поддержать разработчика](https://www.donationalerts.com/r/exa_byte)

## Лицензия
[MIT](LICENSE). У входящих в состав компонентов свои лицензии: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
