# SysMonitor for AJAZZ AKP05

[Русский](#русский) · [English](#english)

## Русский

Плагин для Stream Dock под Windows. Показывает температуру, загрузку и мощность CPU и GPU, использование RAM и VRAM, температуру чиплетов и накопителя, свободное место и скорость сети. Проверен в Stream Dock AJAZZ 2.9.121 на AKP05E.

![Кнопки SysMonitor с показаниями CPU, GPU, памяти и дисков в StreamDock](docs/sysmonitor-ajazz-akp05.png)

### Установка

1. Установите Stream Dock AJAZZ для своего устройства, запустите приложение и убедитесь, что оно видит клавиатуру. Проверенная конфигурация — AKP05E, Stream Dock AJAZZ 2.9.121 и Windows x64 с .NET Framework 4.8.
2. [Скачайте SysMonitor.zip из последнего релиза](https://github.com/timinson/SysMonitor/releases/latest/download/SysMonitor.zip). Если собираете из исходников, используйте архив `dist/SysMonitor.zip`.
3. Полностью закройте Stream Dock через значок в трее. Откройте `%APPDATA%\HotSpot\StreamDock\plugins` в Проводнике и распакуйте туда архив. Если папки `plugins` нет, создайте её. Итоговый путь к манифесту — `%APPDATA%\HotSpot\StreamDock\plugins\com.local.hwinfo.temperatures.sdPlugin\manifest.json`.
4. Запустите Stream Dock. Из раздела **SysMonitor by timinson** перетащите **Свободное место на диске** на клавишу и проверьте, что появилось число. Затем добавьте **Температура CPU** и **Температура GPU**.
5. Для отдельной диагностики скачайте [HWiNFO с официального сайта](https://www.hwinfo.com/download/) и запустите его в режиме **Sensors-only**. Утилита устанавливается отдельно и нужна, если требуется проверить показания датчиков напрямую.

**Если температуры показывают прочерк.** SysMonitor получает датчики от компонента Stream Dock **HWInfoSever** через `127.0.0.1:15500`. Обычный HWiNFO из шага 5 этот сервис не заменяет. В PowerShell выполните `Test-NetConnection 127.0.0.1 -Port 15500`. При `TcpTestSucceeded: False` проверьте установку штатного **System Monitor** в Stream Dock и перезапустите приложение. Если порт доступен, попробуйте выбрать адаптер в настройках действия GPU. Некоторые показатели зависят от оборудования и версии службы.

**Если раздел плагина не появился.** Проверьте путь к `manifest.json`, отсутствие лишней вложенной папки после распаковки и полный выход из Stream Dock через трей перед повторным запуском.

### Настройка клавиши

- **Диск.** Выберите том в настройках действия. По умолчанию используется системный том. Для температуры нужен датчик S.M.A.R.T., привязанный к букве тома.
- **Видеокарта.** В автоматическом режиме плагин отдаёт предпочтение дискретной карте. В настройках действия можно выбрать конкретный адаптер из списка HWInfoSever.
- **Иконка.** Выберите клавишу в редакторе и задайте изображение штатным выбором иконки Stream Dock. Показание выводится в динамическом заголовке поверх изображения. Оставьте заголовок включённым и подберите изображение, на котором хорошо виден текст.

### Крутилка и сенсорная панель AKP05E

Откройте вкладку **Ручка** в Stream Dock. Перетащите **Выбор диска** на свободный сегмент панели над крутилкой. Вращайте крутилку для выбора диска и нажимайте для переключения между свободным местом и температурой.

Перетащите **Сводку системы** на соседний свободный сегмент. Она показывает температуры CPU и GPU, процент использования RAM и свободное место на C:. Сводка занимает один сегмент панели.

### Ограничения

Прочерк означает, что показатель недоступен. Состав датчиков зависит от оборудования и версии сервиса. Скорость сети суммируется по интерфейсам. Свободное место выводится в десятичных ГБ, а объёмы RAM и VRAM пересчитываются из МБ датчика делением на 1024.

### Сборка

В Windows x64 с .NET Framework 4.8 запустите `./build.ps1` из PowerShell. Скрипт собирает плагин и создаёт `dist/SysMonitor.zip`.

## English

A Windows plugin for Stream Dock. It displays CPU and GPU temperature, load, and power, RAM and VRAM usage, CPU chiplet and drive temperatures, free disk space, and network throughput. Tested with Stream Dock AJAZZ 2.9.121 on the AKP05E.

![SysMonitor keys showing CPU, GPU, memory, and disk readings in StreamDock](docs/sysmonitor-ajazz-akp05.png)

### Installation

1. Install Stream Dock AJAZZ for your device, start it, and make sure it detects the keypad. The tested setup is AKP05E, Stream Dock AJAZZ 2.9.121, and Windows x64 with .NET Framework 4.8.
2. [Download SysMonitor.zip from the latest release](https://github.com/timinson/SysMonitor/releases/latest/download/SysMonitor.zip). If building from source, use `dist/SysMonitor.zip`.
3. Quit Stream Dock completely from its system tray icon. Open `%APPDATA%\HotSpot\StreamDock\plugins` in File Explorer and extract the archive there. Create the `plugins` directory if needed. The manifest should be at `%APPDATA%\HotSpot\StreamDock\plugins\com.local.hwinfo.temperatures.sdPlugin\manifest.json`.
4. Start Stream Dock. Drag **Free disk space** from **SysMonitor by timinson** onto a key and check that a value appears. Then add **CPU temperature** and **GPU temperature**.
5. For independent diagnostics, [download HWiNFO from the official website](https://www.hwinfo.com/download/) and run it in **Sensors-only** mode. It is installed separately and is useful for checking hardware readings directly.

**If temperatures show a dash.** SysMonitor reads sensors from Stream Dock's **HWInfoSever** component at `127.0.0.1:15500`. The standalone HWiNFO application in step 5 does not replace this service. In PowerShell, run `Test-NetConnection 127.0.0.1 -Port 15500`. If `TcpTestSucceeded` is `False`, check the built-in **System Monitor** installation in Stream Dock and restart the application. If the port is reachable, try selecting the adapter in the GPU action settings. Available readings depend on your hardware and the service version.

**If the plugin category is missing.** Check the path to `manifest.json` for an extra directory created during extraction, then quit Stream Dock from the tray and start it again.

### Key settings

- **Drive.** Select a volume in the action settings. The default is the system volume. Drive temperature requires a S.M.A.R.T. sensor associated with the selected drive letter.
- **Graphics card.** Automatic selection prefers a discrete GPU. You can also choose an adapter from the HWInfoSever list in the action settings.
- **Icon.** Select the key in the editor and use Stream Dock’s built-in icon chooser to set its image. The reading appears in the dynamic title over the image. Keep the title enabled and choose an image that makes the text easy to read.

### AKP05E dial and touch strip

Open the **Knob** tab in Stream Dock. Drag **Drive selector** onto a free strip segment above a dial. Turn the dial to select a drive and press it to switch between free space and temperature.

Drag **System overview** onto an adjacent free segment. It shows CPU and GPU temperatures, RAM usage as a percentage, and free space on C:. The overview uses one strip segment.

### Limitations

A dash means the reading is unavailable. Sensor availability depends on your hardware and service version. Network throughput is summed across interfaces. Free disk space uses decimal GB. RAM and VRAM readings are converted by dividing the sensor's MB values by 1024.

### Build

On Windows x64 with .NET Framework 4.8, run `./build.ps1` from PowerShell. The script builds the plugin and creates `dist/SysMonitor.zip`.
