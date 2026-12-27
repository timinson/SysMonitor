using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal sealed class Temperatures
{
    const string Prefix = "com.local.hwinfo.temperatures.";
    static readonly string[] SensorActions = {
        "cpu", "gpu", "cpu-load", "gpu-load", "vram", "ram", "cpu-power", "gpu-power",
        "ccd1", "ccd2", "ssd", "network"
    };
    static readonly string[] SensorValues = SensorActions.Concat(new[] {
        "vram-total", "ram-total", "network-up"
    }).ToArray();
    static readonly string[] DiskActions = { "disk", "disk-dial" };
    const string Summary = "strip-summary";
    static readonly Uri SensorEndpoint = new Uri("ws://127.0.0.1:15500");
    readonly Dictionary<string, string> buttons = new Dictionary<string, string>();
    readonly Dictionary<string, string> lastBrand = new Dictionary<string, string>();
    readonly Dictionary<string, string> lastImage = new Dictionary<string, string>();
    readonly SemaphoreSlim gate = new SemaphoreSlim(1);
    readonly Dictionary<string, Options> settings = new Dictionary<string, Options>();
    string currentFrame;
    string inspectorKey;

    sealed class Options
    {
        public string drive = Path.GetPathRoot(Environment.SystemDirectory).TrimEnd('\\');
        public string gpu = "";
        public string brand = "";
        public bool temperature;
    }

    static string[] Drives()
    {
        return DriveInfo.GetDrives().Where(d => d.IsReady)
            .Select(d => d.Name.TrimEnd('\\')).ToArray();
    }

    async Task OptionsFor(ClientWebSocket dock, string key, string action, CancellationToken token)
    {
        var gpus = currentFrame == null ? new string[0] : Sensors.Gpus(currentFrame);
        await Send(dock, new { @event = "sendToPropertyInspector", context = key,
            action = Prefix + action, payload = new { drives = Drives(), gpus } }, token);
    }

    static int Main(string[] args)
    {
        try
        {
            var plugin = new Temperatures();
            if (args.Length == 1 && args[0] == "--icons")
            {
                using (var logo = Image.FromFile("kaban.png"))
                using (var icon = new Bitmap(256, 256))
                using (var graphics = Graphics.FromImage(icon))
                using (var font = new Font("Segoe UI", 42, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var format = new StringFormat { Alignment = StringAlignment.Center })
                {
                    graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    graphics.DrawImage(logo, 30, 0, 196, 196);
                    graphics.DrawString("Monitor", font, Brushes.White, new RectangleF(0, 194, 256, 62), format);
                    icon.Save("monitor.png", ImageFormat.Png);
                }
                foreach (string action in SensorActions.Concat(DiskActions).Concat(new[] { Summary }))
                    File.WriteAllBytes(action + ".png", Convert.FromBase64String(
                        Render(Label(action), "").Substring("data:image/png;base64,".Length)));
                return 0;
            }
            if (args.Length == 1 && args[0] == "--probe")
                return plugin.Probe().GetAwaiter().GetResult();
            plugin.Run(args).GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    static string Argument(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        if (index < 0 || index + 1 >= args.Length)
            throw new ArgumentException("Missing StreamDock argument " + name);
        return args[index + 1];
    }

    async Task Run(string[] args)
    {
        int port = int.Parse(Argument(args, "-port"), CultureInfo.InvariantCulture);
        using (var dock = new ClientWebSocket())
        using (var stop = new CancellationTokenSource())
        {
            var token = stop.Token;
            await dock.ConnectAsync(new Uri("ws://127.0.0.1:" + port), token);
            await Send(dock, new { @event = Argument(args, "-registerEvent"),
                uuid = Argument(args, "-pluginUUID") }, token);
            Task host = ReceiveHost(dock, token);
            Task sensors = ReceiveSensors(dock, token);
            Task disks = ReceiveDisks(dock, token);
            Task finished = await Task.WhenAny(host, sensors, disks);
            stop.Cancel();
            try { await Task.WhenAll(host, sensors, disks); }
            catch (OperationCanceledException) { if (finished.IsFaulted) throw; }
        }
    }

    async Task ReceiveHost(ClientWebSocket dock, CancellationToken token)
    {
        string message;
        while ((message = await Read(dock, token)) != null)
        {
            var frame = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(message);
            object kind, context, action;
            if (!frame.TryGetValue("event", out kind) || !frame.TryGetValue("context", out context))
                continue;
            string key = context as string;
            if (string.IsNullOrEmpty(key))
                continue;
            await gate.WaitAsync(token);
            try
            {
                if (Equals(kind, "willDisappear"))
                {
                    settings.Remove(key);
                    lastBrand.Remove(key);
                    buttons.Remove(key);
                    lastImage.Remove(key);
                }
                if (Equals(kind, "propertyInspectorDidDisappear"))
                    inspectorKey = null;
                string activeAction;
                if (buttons.TryGetValue(key, out activeAction) && activeAction == "disk-dial"
                    && (Equals(kind, "dialRotate") || Equals(kind, "dialDown")))
                {
                    var options = settings[key];
                    if (Equals(kind, "dialDown"))
                        options.temperature = !options.temperature;
                    else
                    {
                        object data, ticks;
                        frame.TryGetValue("payload", out data);
                        var rotation = data as Dictionary<string, object>;
                        int steps;
                        if (rotation == null || !rotation.TryGetValue("ticks", out ticks)
                            || !Int32.TryParse(Convert.ToString(ticks, CultureInfo.InvariantCulture), out steps)
                            || steps == 0)
                            continue;
                        var drives = Drives().OrderBy(item => item).ToArray();
                        if (drives.Length == 0)
                            continue;
                        int index = Math.Max(0, Array.IndexOf(drives, options.drive));
                        options.drive = drives[(index + steps % drives.Length + drives.Length) % drives.Length];
                    }
                    await Send(dock, new { @event = "setSettings", context = key, payload = options }, token);
                    await UpdateButton(dock, key, activeAction, token);
                    continue;
                }
                if ((Equals(kind, "willAppear") || Equals(kind, "didReceiveSettings")
                    || Equals(kind, "sendToPlugin") || Equals(kind, "propertyInspectorDidAppear"))
                    && frame.TryGetValue("action", out action))
                {
                    string id = action as string;
                    if (id == null || !id.StartsWith(Prefix, StringComparison.Ordinal))
                        continue;
                    string metric = id.Substring(Prefix.Length);
                    if (!SensorActions.Contains(metric) && !DiskActions.Contains(metric) && metric != Summary)
                        continue;
                    object payloadObject, config;
                    frame.TryGetValue("payload", out payloadObject);
                    var payload = payloadObject as Dictionary<string, object>;
                    if (Equals(kind, "propertyInspectorDidAppear") ||
                        (payload != null && payload.ContainsKey("request")))
                    {
                        inspectorKey = key;
                        await OptionsFor(dock, key, metric, token);
                        continue;
                    }
                    var options = new Options();
                    if (payload != null && payload.TryGetValue("settings", out config) && config != null)
                        options = new JavaScriptSerializer().ConvertToType<Options>(config);
                    if (String.IsNullOrEmpty(options.drive) || !System.Text.RegularExpressions.Regex.IsMatch(options.drive, "^[A-Z]:$"))
                        options.drive = new Options().drive;
                    settings[key] = options;
                    buttons[key] = metric;
                    lastImage.Remove(key);
                    await UpdateButton(dock, key, metric, token);
                }
            }
            finally { gate.Release(); }
        }
    }

    async Task ReceiveSensors(ClientWebSocket dock, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            using (var sensor = new ClientWebSocket())
            {
                try
                {
                    using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        deadline.CancelAfter(6000);
                        await sensor.ConnectAsync(SensorEndpoint, deadline.Token);
                    }
                    while (!token.IsCancellationRequested)
                    {
                        string message = await ReadSensor(sensor, token);
                        if (message == null)
                            break;
                        if (message.Contains("\"getAllSensorsData\""))
                            await Publish(dock, message, false, token);
                    }
                }
                catch (WebSocketException) { if (dock.State != WebSocketState.Open) throw; }
                catch (OperationCanceledException) { if (token.IsCancellationRequested) throw; }
            }
            await Publish(dock, null, false, token);
            await Task.Delay(2000, token);
        }
    }

    static async Task<string> ReadSensor(ClientWebSocket socket, CancellationToken token)
    {
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            deadline.CancelAfter(6000);
            return await Read(socket, deadline.Token);
        }
    }

    async Task<int> Probe()
    {
        using (var sensor = new ClientWebSocket())
        using (var deadline = new CancellationTokenSource(6000))
        {
            await sensor.ConnectAsync(SensorEndpoint, deadline.Token);
            var message = await Read(sensor, deadline.Token);
            var readings = Sensors.Parse(message, "", new Options().drive);
            if (readings == null || readings.All(value => !value.HasValue))
                return 1;
            for (int i = 0; i < readings.Length; i++)
                Console.WriteLine("{0}: {1:F2}", SensorValues[i], readings[i]);
            foreach (string disk in Drives())
                Console.WriteLine("{0}: {1:F1} GB", disk, FreeSpace(disk));
            return 0;
        }
    }

    async Task ReceiveDisks(ClientWebSocket dock, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            await Publish(dock, null, true, token);
            await Task.Delay(TimeSpan.FromSeconds(15), token);
        }
    }

    static double? FreeSpace(string action)
    {
        try
        {
            var drive = new DriveInfo(action);
            return drive.AvailableFreeSpace / 1000000000.0;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    async Task Publish(ClientWebSocket dock, string message, bool disks, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            if (!disks)
            {
                bool reconnected = currentFrame == null && message != null;
                currentFrame = message;
                if (reconnected && inspectorKey != null && buttons.ContainsKey(inspectorKey))
                    await OptionsFor(dock, inspectorKey, buttons[inspectorKey], token);
            }
            foreach (var button in buttons)
                if (button.Value == Summary || button.Value == "disk-dial" || disks == (button.Value == "disk"))
                    await UpdateButton(dock, button.Key, button.Value, token);
        }
        finally { gate.Release(); }
    }

    async Task UpdateButton(ClientWebSocket dock, string key, string action, CancellationToken token)
    {
        Options options = settings[key];
        if (action == Summary || action == "disk-dial")
        {
            await UpdateSurface(dock, key, action, options, token);
            return;
        }
        double? reading = null;
        double? companion = null;
        if (action == "disk")
            reading = FreeSpace(options.drive);
        else if (currentFrame != null)
        {
            var data = Sensors.Parse(currentFrame, options.gpu, options.drive);
            if (data != null)
            {
                reading = data[Array.IndexOf(SensorValues, action)];
                int index = Array.IndexOf(SensorValues, action + (action == "network" ? "-up" : "-total"));
                if (index >= 0)
                    companion = data[index];
            }
        }
        string value = DisplayValue(action, reading, companion);
        Color brandColor = BrandColor(action, options.brand);
        string brand = brandColor.IsEmpty ? "" : options.brand;
        string driveLabel = action == "disk" ? "FREE " + options.drive
            : action == "ssd" ? "DISK " + options.drive : null;
        string header = driveLabel ?? brand;
        string previousBrand;
        if (!lastBrand.TryGetValue(key, out previousBrand))
            previousBrand = "";
        if (previousBrand != header)
        {
            await Send(dock, new { @event = "setImage", context = key,
                payload = new { image = Render(driveLabel ?? Label(action), "", brand, brandColor), target = 0 } }, token);
            lastBrand[key] = header;
        }
        value = "\u00a0\n" + value + (UsesRaisedValue(action) ? "\n\u00a0" : "");
        string previous;
        if (lastImage.TryGetValue(key, out previous) && previous == value)
            return;
        await Send(dock, new { @event = "setTitle", context = key,
            payload = new { title = value, target = 0 } }, token);
        lastImage[key] = value;
    }

    async Task UpdateSurface(ClientWebSocket dock, string key, string action, Options options, CancellationToken token)
    {
        bool summary = action == Summary;
        var data = currentFrame == null ? null : Sensors.Parse(currentFrame, "", options.drive);
        string[] labels = summary ? new[] { "CPU", "GPU", "RAM", "FREE C:" }
            : new[] { (options.temperature ? "DISK " : "FREE ") + options.drive };
        string[] readings = summary
            ? new[] { Format(data == null ? null : data[0], "F0") + "°C",
                Format(data == null ? null : data[1], "F0") + "°C",
                Format(data == null || data[13].GetValueOrDefault() <= 0 ? null : 100 * data[5] / data[13], "F0") + "%",
                Format(FreeSpace("C:"), "F0") + " GB" }
            : new[] { options.temperature
                ? Format(data == null ? null : data[10], "F0") + "°C"
                : Format(FreeSpace(options.drive), "F0") + " GB" };
        string content = String.Join("|", labels.Concat(readings));
        string previous;
        if (lastImage.TryGetValue(key, out previous) && previous == content)
            return;
        if (!summary)
            await Send(dock, new { @event = "setTitle", context = key,
                payload = new { title = labels[0] + "\n" + readings[0], target = 0 } }, token);
        await Send(dock, new { @event = "setImage", context = key,
            payload = new { image = RenderSurface(labels, readings), target = 0 } }, token);
        lastImage[key] = content;
    }

    static string RenderSurface(string[] labels, string[] readings)
    {
        const int tileWidth = 112;
        bool overview = labels.Length == 4;
        using (var bitmap = new Bitmap(224, 128))
        using (var graphics = Graphics.FromImage(bitmap))
        using (var labelFont = new Font("Segoe UI", overview ? 18 : 25, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var readingFont = new Font("Segoe UI", overview ? 22 : 30, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var layout = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        using (var stream = new MemoryStream())
        {
            graphics.Clear(Color.FromArgb(18, 24, 34));
            graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            for (int index = 0; index < labels.Length; index++)
            {
                int left = index % 2 * tileWidth;
                int top = overview ? index / 2 * 64 : 13;
                int width = overview ? tileWidth : 224;
                graphics.DrawString(labels[index], labelFont, Brushes.LightSkyBlue, new RectangleF(left, top + 4, width, overview ? 25 : 39), layout);
                graphics.DrawString(readings[index], readingFont, Brushes.White, new RectangleF(left, top + (overview ? 28 : 44), width, overview ? 31 : 52), layout);
            }
            bitmap.Save(stream, ImageFormat.Png);
            return "data:image/png;base64," + Convert.ToBase64String(stream.ToArray());
        }
    }

    static string Label(string action, string drive = "C:")
    {
        if (action == Summary) return "SYS";
        if (action == "disk-dial") return "DRIVES";
        if (action == "disk") return "";
        if (action == "ssd") return "DISK";
        if (action.StartsWith("ccd", StringComparison.Ordinal) || action == "vram" || action == "ram")
            return action.ToUpperInvariant();
        if (action == "network")
            return "NET MB/s";
        return action.StartsWith("cpu", StringComparison.Ordinal) ? "CPU" : "GPU";
    }

    static string DisplayValue(string action, double? value, double? companion)
    {
        if (action == "vram" || action == "ram")
            return Format(value, "F1") + "/" + Format(companion, "F0") + " GB";
        if (action == "network")
            return "↓" + Format(value, "0.0") + "\n↑" + Format(companion, "0.0");
        return Format(value, "F0") + Unit(action);
    }

    static string Format(double? number, string format)
    {
        return number.HasValue ? number.Value.ToString(format, CultureInfo.InvariantCulture) : "--";
    }

    static string Unit(string action)
    {
        if (action == "disk")
            return " GB";
        if (action.EndsWith("-power", StringComparison.Ordinal))
            return " W";
        return action.EndsWith("-load", StringComparison.Ordinal) ? "%" : "°C";
    }

    static Color BrandColor(string action, string brand)
    {
        bool cpu = action.StartsWith("cpu", StringComparison.Ordinal) || action == "ccd1" || action == "ccd2";
        bool gpu = action.StartsWith("gpu", StringComparison.Ordinal) || action == "vram";
        if ((cpu || gpu) && brand == "AMD") return Color.FromArgb(255, 100, 105);
        if (cpu && brand == "Intel") return Color.FromArgb(105, 181, 255);
        if (gpu && brand == "NVIDIA") return Color.FromArgb(136, 211, 76);
        return Color.Empty;
    }

    static bool UsesRaisedValue(string action)
    {
        return action.StartsWith("cpu", StringComparison.Ordinal) || action.StartsWith("gpu", StringComparison.Ordinal)
            || action == "ram" || action == "vram" || action == "disk" || action == "ssd";
    }

    static string Render(string label, string value, string brand = "", Color brandColor = default(Color))
    {
        using (var bitmap = new Bitmap(144, 144))
        using (var graphics = Graphics.FromImage(bitmap))
        using (var nameFont = new Font("Segoe UI", 26, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var valueFont = new Font("Segoe UI", value.Length > 7 ? 23 : value.EndsWith(" GB") ? 30 : 43,
            FontStyle.Bold, GraphicsUnit.Pixel))
        using (var format = new StringFormat { Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center })
        using (var stream = new MemoryStream())
        {
            graphics.Clear(Color.FromArgb(18, 24, 34));
            graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            bool raised = UsesRaisedValue(label.ToLowerInvariant())
                || label.StartsWith("FREE ", StringComparison.Ordinal)
                || label.StartsWith("DISK ", StringComparison.Ordinal);
            int labelTop = label == "NET MB/s" ? 6 : raised ? 22 : 37;
            if (brand.Length == 0)
                graphics.DrawString(label, nameFont, Brushes.LightSkyBlue, new RectangleF(0, labelTop, 144, 34), format);
            else
            {
                using (var brandFont = new Font("Segoe UI", 18, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var brush = new SolidBrush(brandColor))
                using (var textFormat = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center })
                {
                    float labelWidth = graphics.MeasureString(label, brandFont, PointF.Empty, textFormat).Width;
                    float brandWidth = graphics.MeasureString(brand, brandFont, PointF.Empty, textFormat).Width;
                    const int gap = 5;
                    float left = (144 - labelWidth - gap - brandWidth) / 2;
                    graphics.DrawString(label, brandFont, Brushes.LightSkyBlue, new RectangleF(left, labelTop, labelWidth + 1, 34), textFormat);
                    graphics.DrawString(brand, brandFont, brush, new RectangleF(left + labelWidth + gap, labelTop, brandWidth + 1, 34), textFormat);
                }
            }
            graphics.DrawString(value, valueFont, Brushes.White, new RectangleF(0, 49, 144, 76), format);
            bitmap.Save(stream, ImageFormat.Png);
            return "data:image/png;base64," + Convert.ToBase64String(stream.ToArray());
        }
    }

    static Task Send(ClientWebSocket socket, object frame, CancellationToken token)
    {
        var bytes = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(frame));
        return socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, token);
    }

    static async Task<string> Read(ClientWebSocket socket, CancellationToken token)
    {
        var buffer = new byte[16384];
        using (var stream = new MemoryStream())
        {
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                if (result.MessageType == WebSocketMessageType.Close)
                    return null;
                stream.Write(buffer, 0, result.Count);
                if (stream.Length > 2097152)
                    throw new InvalidDataException("StreamDock message exceeds 2 MiB");
            } while (!result.EndOfMessage);
            return Encoding.UTF8.GetString(stream.ToArray());
        }
    }
}
