using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml.Linq;

namespace ET
{
    public sealed class NodeMaintenance : Singleton<NodeMaintenance>, ISingletonAwake
    {
        private const long HeartbeatSeconds = 20;
        private string processBoot;
        private string directory;
        private string pod;
        private bool stopped;
        // 各场景分属不同 Fiber，共用同一份 Pod 清单与就绪凭据。
        private readonly object statusLock = new();
        private readonly HashSet<(string Role, string Scene, int Zone)> required = new();
        private readonly Dictionary<(string Role, string Scene, int Zone), long> readyUntil = new();
        private string processIdentity;
        public static bool Enabled => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ET_MAINTENANCE_DIR"));

        public void Awake()
        {
            this.directory = DirectoryPath();
            this.pod = Environment.GetEnvironmentVariable("ET_POD_UID") ?? "";
            this.processBoot = Guid.NewGuid().ToString("N");
        }

        protected override void Destroy()
        {
            lock (this.statusLock)
            {
                this.stopped = true;
                this.required.Clear();
                this.readyUntil.Clear();
                try
                {
                    string file = Path.Combine(this.directory, "ready");
                    if (File.Exists(file) && File.ReadAllText(file).StartsWith(this.pod + " " + this.processBoot + " ", StringComparison.Ordinal))
                        File.Delete(file);
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    Log.Warning($"Maintenance readiness withdrawal failed: {error.Message}");
                }
            }
        }

        private static string DirectoryPath()
        {
            string path = Environment.GetEnvironmentVariable("ET_MAINTENANCE_DIR");
            if (!Path.IsPathRooted(path)) throw new ArgumentException("ET_MAINTENANCE_DIR must be absolute");
            return path;
        }

        public static string Marker(string legacyVariable)
        {
            return Enabled ? Path.Combine(DirectoryPath(), "drain") : Environment.GetEnvironmentVariable(legacyVariable);
        }

        public static void Inventory(XElement[] scenes, bool complete)
        {
            if (!Enabled) return;
            var owner = Instance ?? throw new InvalidOperationException("Maintenance singleton must be registered before inventory");
            owner.SetInventory(scenes, complete);
        }

        private void SetInventory(XElement[] scenes, bool complete)
        {
            lock (this.statusLock)
            {
                if (this.stopped) return;
                Directory.CreateDirectory(directory);
                File.Delete(Path.Combine(directory, "ready"));
                this.required.Clear();
                if (!complete) this.readyUntil.Clear();
                foreach (XElement row in scenes)
                {
                    var key = ((string)row.Attribute("role"), (string)row.Attribute("name"), (int)row.Attribute("zone"));
                    if (!this.required.Add(key)) throw new InvalidDataException("Duplicate maintenance scene: " + key);
                }
                var inventory = new XElement("inventory", new XAttribute("process", this.processBoot), new XAttribute("pod", pod),
                    new XAttribute("complete", complete), scenes);
                Write("inventory.xml", inventory.ToString(SaveOptions.DisableFormatting));
                if (!complete) this.required.Clear();
                UpdateProbe(LinuxUptimeSeconds());
            }
        }

        public static void Publish(string role, string scene, string boot, bool ready, bool draining,
                int free, int active, int pending, string capabilities = "", int zone = 0)
        {
            Instance?.PublishStatus(role, scene, boot, ready, draining, free, active, pending, capabilities, zone);
        }

        private void PublishStatus(string role, string scene, string boot, bool ready, bool draining,
                int free, int active, int pending, string capabilities, int zone)
        {
            try
            {
                lock (this.statusLock)
                {
                    if (this.stopped) return;
                    string marker = Path.Combine(directory, "drain");
                    bool marked = File.Exists(marker);
                    string drainId = draining && marked ? File.ReadAllText(marker).Trim() : "";
                    long uptime = LinuxUptimeSeconds();
                    var key = (role, scene, zone);
                    bool usable = ready && !draining && !marked && !string.IsNullOrEmpty(boot) && free >= 0 && active >= 0 && pending >= 0;
                    if (!usable)
                    {
                        this.readyUntil.Remove(key);
                        if (this.required.Contains(key)) File.Delete(Path.Combine(directory, "ready"));
                    }
                    var status = new XElement("status", new XAttribute("role", role), new XAttribute("scene", scene),
                        new XAttribute("zone", zone), new XAttribute("boot", boot), new XAttribute("process", this.processBoot),
                        new XAttribute("ready", ready), new XAttribute("draining", draining), new XAttribute("drainId", drainId),
                        new XAttribute("free", free), new XAttribute("active", active), new XAttribute("pending", pending),
                        new XAttribute("capabilities", capabilities), new XAttribute("time", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
                    string name = Convert.ToBase64String(Encoding.UTF8.GetBytes(scene)).TrimEnd('=').Replace('/', '_').Replace('+', '-');
                    Write(role + "-" + zone.ToString(CultureInfo.InvariantCulture) + "-" + name + ".status", status.ToString(SaveOptions.DisableFormatting));
                    if (usable && uptime >= 0) this.readyUntil[key] = uptime + HeartbeatSeconds;
                    UpdateProbe(uptime);
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Log.Warning($"Maintenance heartbeat unavailable for {scene}: {error.Message}");
            }
        }

        // /proc/uptime 与容器探针共用单调时钟，NTP 校时不延长过期状态。
        private static long LinuxUptimeSeconds()
        {
            if (!File.Exists("/proc/uptime")) return -1;
            string line = File.ReadAllText("/proc/uptime");
            int point = line.IndexOf('.');
            return point > 0 && long.TryParse(line.Substring(0, point), NumberStyles.None, CultureInfo.InvariantCulture, out long value) ? value : -1;
        }

        private void UpdateProbe(long uptime)
        {
            string path = Path.Combine(directory, "ready");
            if (uptime < 0 || string.IsNullOrEmpty(pod) || this.required.Count == 0 || File.Exists(Path.Combine(directory, "drain")))
            {
                File.Delete(path);
                return;
            }
            long earliest = long.MaxValue;
            foreach (var scene in this.required)
            {
                if (!this.readyUntil.TryGetValue(scene, out long expiry) || expiry <= uptime)
                {
                    File.Delete(path);
                    return;
                }
                earliest = Math.Min(earliest, expiry);
            }
            if (processIdentity == null)
            {
                // 用实际 ET PID 与内核 starttime 区分容器重启、同容器重启及 PID 复用。
                string stat = File.ReadAllText("/proc/self/stat");
                int end = stat.LastIndexOf(')');
                string[] fields = stat.Substring(end + 1).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                int first = stat.IndexOf(' ');
                if (first < 1 || fields.Length < 20 || !int.TryParse(stat.Substring(0, first), NumberStyles.None, CultureInfo.InvariantCulture, out int pid) ||
                    !ulong.TryParse(fields[19], NumberStyles.None, CultureInfo.InvariantCulture, out ulong start))
                {
                    File.Delete(path);
                    return;
                }
                processIdentity = pid.ToString(CultureInfo.InvariantCulture) + " " + start.ToString(CultureInfo.InvariantCulture);
            }
            Write("ready", pod + " " + this.processBoot + " " + processIdentity + " " + earliest.ToString(CultureInfo.InvariantCulture));
        }

        private void Write(string name, string data)
        {
            Directory.CreateDirectory(directory);
            string file = Path.Combine(directory, name);
            string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, data + Environment.NewLine);
                if (File.Exists(file)) File.Replace(temporary, file, null);
                else File.Move(temporary, file);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
