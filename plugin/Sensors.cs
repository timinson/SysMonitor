using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Web.Script.Serialization;

internal static class Sensors
{
    private static readonly object CacheLock = new object();
    private static string cachedMessage;
    private static Dictionary<string, object> cachedGroups;

    public static double?[] Parse(string message, string gpu, string drive)
    {
        var groups = Groups(message);
        if (groups == null)
            return null;

        var gpuGroups = GpuGroups(groups);
        object gpuSensors;
        if (String.IsNullOrWhiteSpace(gpu))
        {
            gpuSensors = gpuGroups
                .OrderByDescending(group => IsDiscrete(group.Key))
                .ThenByDescending(group => VideoMemory(group.Value) ?? 0)
                .Select(group => group.Value)
                .FirstOrDefault();
        }
        else
        {
            gpuSensors = gpuGroups.FirstOrDefault(group =>
                String.Equals(group.Key, gpu, StringComparison.OrdinalIgnoreCase)).Value;
        }

        string driveSuffix = "[" + (String.IsNullOrWhiteSpace(drive) ? "C" : drive.Trim().TrimEnd(':')) + ":]";
        var cpu = groups.Where(group => Starts(group.Key, "CPU [")).Select(group => group.Value).ToArray();
        var system = groups.Where(group => Starts(group.Key, "System:")).Select(group => group.Value).ToArray();
        var storage = groups.Where(group => Starts(group.Key, "S.M.A.R.T.:")
            && group.Key.EndsWith(driveSuffix, StringComparison.OrdinalIgnoreCase))
            .Select(group => group.Value);
        double? vramUsed = Read(gpuSensors, "GPU Memory Allocated [Other]", "MB")
            ?? Read(gpuSensors, "GPU Memory Usage [Other]", "MB")
            ?? Read(gpuSensors, "GPU D3D Memory Dedicated [Other]", "MB");
        double? ramUsed = Find(system, "Physical Memory Used [Other]", "MB");
        double? ramFree = Find(system, "Physical Memory Available [Other]", "MB");

        return new[] {
            Find(cpu, "CPU (Tctl/Tdie) [Temperature]", "C")
                ?? Find(cpu, "CPU Package [Temperature]", "C")
                ?? Find(cpu, "CPU Die (average) [Temperature]", "C"),
            Read(gpuSensors, "GPU Temperature [Temperature]", "C"),
            Find(cpu, "Total CPU Usage [Usage]", "%"),
            Read(gpuSensors, "GPU Core Load [Usage]", "%")
                ?? Read(gpuSensors, "GPU Utilization [Usage]", "%"),
            vramUsed / 1024,
            ramUsed / 1024,
            Find(cpu, "CPU Package Power [Power]", "W"),
            Read(gpuSensors, "GPU Power [Power]", "W")
                ?? Read(gpuSensors, "GPU Total Board Power [Power]", "W")
                ?? Read(gpuSensors, "GPU ASIC Power [Power]", "W"),
            Find(cpu, "CPU CCD1 (Tdie) [Temperature]", "C"),
            Find(cpu, "CPU CCD2 (Tdie) [Temperature]", "C"),
            Find(storage, "Drive Temperature [Temperature]", "C"),
            NetworkRate(groups, "Current DL rate [Other]"),
            VideoMemory(gpuSensors) / 1024,
            (ramUsed + ramFree) / 1024,
            NetworkRate(groups, "Current UP rate [Other]")
        };
    }

    public static string[] Gpus(string message)
    {
        var groups = Groups(message);
        return groups == null ? new string[0] : GpuGroups(groups).Select(group => group.Key).ToArray();
    }

    private static Dictionary<string, object> Groups(string message)
    {
        if (message == null)
            return null;
        lock (CacheLock)
        {
            if (ReferenceEquals(message, cachedMessage))
                return cachedGroups;
            cachedMessage = message;
            cachedGroups = null;
            try
            {
                var frame = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(message);
                object sensors;
                if (frame != null && frame.TryGetValue("getAllSensorsData", out sensors))
                    cachedGroups = sensors as Dictionary<string, object>;
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return cachedGroups;
        }
    }

    private static IEnumerable<KeyValuePair<string, object>> GpuGroups(Dictionary<string, object> groups)
    {
        return groups.Where(group => Starts(group.Key, "GPU ["));
    }

    private static bool IsDiscrete(string name)
    {
        if (name.IndexOf("iGPU", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("integrated", StringComparison.OrdinalIgnoreCase) >= 0)
            return false;
        return name.IndexOf("dGPU", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("Radeon RX", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("Radeon Pro", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("Intel Arc", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool Starts(string value, string prefix)
    {
        return value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static double? VideoMemory(object group)
    {
        return Read(group, "GPU Memory Total [Other]", "MB")
            ?? (Read(group, "GPU Memory Allocated [Other]", "MB")
                + Read(group, "GPU Memory Available [Other]", "MB"));
    }

    private static double? Find(IEnumerable<object> groups, string name, string units)
    {
        return groups.Select(group => Read(group, name, units)).FirstOrDefault(value => value.HasValue);
    }

    private static double? Read(object group, string name, string units)
    {
        var readings = group as Dictionary<string, object>;
        object series;
        if (readings == null || !readings.TryGetValue(name, out series))
            return null;
        var items = series as IList;
        if (items == null || items.Count == 0)
            return null;

        var sample = items[0] as Dictionary<string, object>;
        object raw, unit;
        double number;
        if (sample != null && sample.TryGetValue("units", out unit) && Equals(unit, units)
            && sample.TryGetValue("value", out raw)
            && double.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture),
                NumberStyles.Float, CultureInfo.InvariantCulture, out number)
            && !double.IsNaN(number) && !double.IsInfinity(number))
            return number;
        return null;
    }

    private static double? NetworkRate(Dictionary<string, object> groups, string name)
    {
        var rates = groups.Where(group => Starts(group.Key, "Network:"))
            .Select(group => Read(group.Value, name, "KB/s"))
            .Where(rate => rate.HasValue).ToArray();
        return rates.Length == 0 ? (double?)null : rates.Sum() / 1024;
    }
}
