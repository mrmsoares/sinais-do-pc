using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using SinaisDoPC.Core.Native;

namespace SinaisDoPC.Core.Monitoring
{
    public sealed class DiskStat
    {
        public string Letter;          // "C:"
        public string Label;
        public string FileSystem;
        public string DriveKind;       // Fixo, Removível
        public ulong Total, Free;
        public ulong Used => Total > Free ? Total - Free : 0;
        public double UsedPct => Total == 0 ? 0 : 100.0 * Used / Total;
        public double? ReadBps, WriteBps, ActivePct;
        /// <summary>Unidade virtual de serviço de nuvem (ex.: Google Drive para computador).</summary>
        public bool IsCloudVirtual;
    }

    public sealed class GpuStat
    {
        public string Name;
        public double? Utilization;
        public ulong? DedicatedUsed;
        public ulong? DedicatedTotal;
        public int? TemperatureC;
        public string TemperatureSource;
    }

    public sealed class ProcStat
    {
        public string Name;
        public int Count;
        public double CpuPct;
        public ulong PrivateBytes;
        public double IoBps;
        public double WriteBps;
        public ulong WriteBytesTotal; // acumulado desde o início do processo (soma do grupo)
    }

    public sealed class Snapshot
    {
        public DateTime Time;
        public double? Cpu;
        public string CpuSource;
        public ulong MemTotal, MemAvail;
        public ulong MemUsed => MemTotal > MemAvail ? MemTotal - MemAvail : 0;
        public double MemPct => MemTotal == 0 ? 0 : 100.0 * MemUsed / MemTotal;
        public ulong CommitUsed, CommitLimit;
        public List<DiskStat> Disks = new List<DiskStat>();
        public List<GpuStat> Gpus = new List<GpuStat>();
        public List<ProcStat> Processes; // null quando a coleta detalhada está desligada
        public TimeSpan Uptime;
        public int LogicalProcessors;
    }

    /// <summary>
    /// Coleta periódica (padrão: 2 s) de processador, memória, discos, GPU e processos.
    /// A coleta detalhada (GPU e processos) só roda quando alguma tela está visível ou
    /// quando o rastreador de gravação pede uma amostra, para manter o consumo baixo.
    /// </summary>
    public sealed class SystemMonitor : IDisposable
    {
        public const int HistorySeconds = 60;
        readonly int _intervalMs;
        readonly Timer _timer;
        readonly PdhQuery _pdh;
        readonly IntPtr _cpuUtility, _cpuTime, _diskRead, _diskWrite, _diskIdle;
        PdhQuery _gpuPdh;
        IntPtr _gpuEngine, _gpuMem;
        List<Dxgi.Adapter> _adapters;
        readonly ProcessSampler _procs = new ProcessSampler();
        readonly object _histLock = new object();
        readonly Queue<double> _cpuHistory = new Queue<double>();
        readonly Queue<double> _memHistory = new Queue<double>();
        int _detailRequests;
        long _lastSysIdle, _lastSysKernel, _lastSysUser;
        bool _disposed;
        int _busy;

        public event Action<Snapshot> Sampled;
        public Snapshot Last { get; private set; }

        public SystemMonitor(int intervalMs = 2000)
        {
            _intervalMs = intervalMs;
            _pdh = new PdhQuery();
            // "% Processor Utility" é a métrica que o Gerenciador de Tarefas usa no Windows 10/11.
            _cpuUtility = _pdh.Add(@"\Processor Information(_Total)\% Processor Utility");
            if (_cpuUtility == IntPtr.Zero) _cpuTime = _pdh.Add(@"\Processor(_Total)\% Processor Time");
            _diskRead = _pdh.Add(@"\LogicalDisk(*)\Disk Read Bytes/sec");
            _diskWrite = _pdh.Add(@"\LogicalDisk(*)\Disk Write Bytes/sec");
            _diskIdle = _pdh.Add(@"\LogicalDisk(*)\% Idle Time");
            _pdh.Collect();
            Win32.GetSystemTimes(out _lastSysIdle, out _lastSysKernel, out _lastSysUser);
            _timer = new Timer(Tick, null, 500, _intervalMs);
        }

        /// <summary>Liga a coleta detalhada enquanto o objeto retornado não for descartado.</summary>
        public IDisposable RequestDetail()
        {
            Interlocked.Increment(ref _detailRequests);
            return new Releaser(() => Interlocked.Decrement(ref _detailRequests));
        }

        sealed class Releaser : IDisposable
        {
            Action _a;
            public Releaser(Action a) { _a = a; }
            public void Dispose() { var a = Interlocked.Exchange(ref _a, null); a?.Invoke(); }
        }

        public double[] CpuHistory() { lock (_histLock) return _cpuHistory.ToArray(); }
        public double[] MemHistory() { lock (_histLock) return _memHistory.ToArray(); }

        /// <summary>Amostra de processos sob demanda (usada pelo rastreador de gravação).</summary>
        public List<ProcStat> SampleProcessesNow() => _procs.Sample(Environment.ProcessorCount);

        void Tick(object _)
        {
            if (_disposed || Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                var s = new Snapshot { Time = DateTime.Now, LogicalProcessors = Environment.ProcessorCount };
                _pdh.Collect();

                double? cpu = _pdh.Value(_cpuUtility);
                if (cpu.HasValue) s.CpuSource = "Processor Utility (igual ao Gerenciador de Tarefas)";
                else
                {
                    cpu = _pdh.Value(_cpuTime);
                    if (cpu.HasValue) s.CpuSource = "Processor Time";
                }
                long idle, kernel, user;
                if (Win32.GetSystemTimes(out idle, out kernel, out user))
                {
                    long di = idle - _lastSysIdle, dk = kernel - _lastSysKernel, du = user - _lastSysUser;
                    _lastSysIdle = idle; _lastSysKernel = kernel; _lastSysUser = user;
                    if (!cpu.HasValue && dk + du > 0)
                    {
                        cpu = 100.0 * (dk + du - di) / (dk + du);
                        s.CpuSource = "GetSystemTimes";
                    }
                }
                if (cpu.HasValue) s.Cpu = Math.Max(0, Math.Min(100, cpu.Value));

                var m = new Win32.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(Win32.MEMORYSTATUSEX)) };
                if (Win32.GlobalMemoryStatusEx(ref m))
                {
                    s.MemTotal = m.ullTotalPhys;
                    s.MemAvail = m.ullAvailPhys;
                    s.CommitLimit = m.ullTotalPageFile;
                    s.CommitUsed = m.ullTotalPageFile - m.ullAvailPageFile;
                }
                s.Uptime = TimeSpan.FromMilliseconds(Win32.GetTickCount64());
                s.Disks = ReadDisks();

                bool detail = Volatile.Read(ref _detailRequests) > 0;
                if (detail)
                {
                    s.Gpus = ReadGpus();
                    s.Processes = _procs.Sample(s.LogicalProcessors);
                }

                lock (_histLock)
                {
                    _cpuHistory.Enqueue(s.Cpu ?? 0);
                    _memHistory.Enqueue(s.MemPct);
                    int max = HistorySeconds * 1000 / _intervalMs;
                    while (_cpuHistory.Count > max) _cpuHistory.Dequeue();
                    while (_memHistory.Count > max) _memHistory.Dequeue();
                }
                Last = s;
                Sampled?.Invoke(s);
            }
            catch (Exception ex) { AppLog.Error("monitor", ex); }
            finally { Volatile.Write(ref _busy, 0); }
        }

        List<DiskStat> ReadDisks()
        {
            var read = ToDict(_pdh.Values(_diskRead));
            var write = ToDict(_pdh.Values(_diskWrite));
            var idle = ToDict(_pdh.Values(_diskIdle));
            var list = new List<DiskStat>();
            foreach (var v in VolumeInfo.LocalVolumes())
            {
                var d = new DiskStat
                {
                    Letter = v.Letter, Label = v.Label, FileSystem = v.FileSystem, DriveKind = v.Kind,
                    Total = v.Total, Free = v.Free, IsCloudVirtual = v.IsCloudVirtual,
                };
                double x;
                if (read.TryGetValue(v.Letter, out x)) d.ReadBps = x;
                if (write.TryGetValue(v.Letter, out x)) d.WriteBps = x;
                if (idle.TryGetValue(v.Letter, out x)) d.ActivePct = Math.Max(0, Math.Min(100, 100 - x));
                list.Add(d);
            }
            return list;
        }

        static Dictionary<string, double> ToDict(List<KeyValuePair<string, double>> l)
        {
            var d = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in l) d[kv.Key] = kv.Value;
            return d;
        }

        List<GpuStat> ReadGpus()
        {
            var result = new List<GpuStat>();
            try
            {
                if (_adapters == null)
                {
                    _adapters = Dxgi.Enumerate().Where(a => !a.Software).ToList();
                    _gpuPdh = new PdhQuery();
                    _gpuEngine = _gpuPdh.Add(@"\GPU Engine(*)\Utilization Percentage");
                    _gpuMem = _gpuPdh.Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
                    _gpuPdh.Collect();
                    Thread.Sleep(50);
                }
                _gpuPdh.Collect();
                // Mesma regra do Gerenciador de Tarefas: soma por motor (todas as instâncias de processo)
                // e usa o motor mais ocupado do adaptador.
                var engines = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in _gpuPdh.Values(_gpuEngine))
                {
                    string n = kv.Key;
                    int iLuid = n.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
                    int iType = n.IndexOf("_engtype_", StringComparison.OrdinalIgnoreCase);
                    if (iLuid < 0) continue;
                    string engineKey = iType > iLuid ? n.Substring(iLuid, iType - iLuid) : n.Substring(iLuid);
                    double cur; engines.TryGetValue(engineKey, out cur);
                    engines[engineKey] = cur + kv.Value;
                }
                var mem = _gpuPdh.Values(_gpuMem);
                var nv = Nvml.Devices();
                foreach (var a in _adapters)
                {
                    var g = new GpuStat { Name = a.Name, DedicatedTotal = a.DedicatedVideoMemory > 0 ? (ulong?)a.DedicatedVideoMemory : null };
                    double max = -1;
                    foreach (var e in engines)
                        if (e.Key.StartsWith(a.LuidKey, StringComparison.OrdinalIgnoreCase)) max = Math.Max(max, e.Value);
                    if (max >= 0) g.Utilization = Math.Min(100, max);
                    foreach (var kv in mem)
                        if (kv.Key.StartsWith(a.LuidKey, StringComparison.OrdinalIgnoreCase))
                            g.DedicatedUsed = (g.DedicatedUsed ?? 0) + (ulong)Math.Max(0, kv.Value);
                    if (a.VendorId == 0x10DE && nv.Count > 0)
                    {
                        var dev = nv.Count == 1 ? nv[0] : nv.FirstOrDefault(x => a.Name.IndexOf(x.Name.Replace("NVIDIA ", ""), StringComparison.OrdinalIgnoreCase) >= 0);
                        if (dev != null)
                        {
                            g.TemperatureC = Nvml.Temperature(dev);
                            if (g.TemperatureC.HasValue) g.TemperatureSource = "NVML (driver NVIDIA)";
                            var mm = Nvml.Memory(dev);
                            if (mm.HasValue && mm.Value.Total > 0) g.DedicatedTotal = mm.Value.Total;
                        }
                    }
                    result.Add(g);
                }
            }
            catch (Exception ex) { AppLog.Error("gpu", ex); }
            return result;
        }

        public void Dispose()
        {
            _disposed = true;
            _timer.Dispose();
            _pdh.Dispose();
            _gpuPdh?.Dispose();
            Nvml.Close();
        }
    }

    /// <summary>Volumes locais (exclui unidades de rede para nunca travar a coleta).</summary>
    public sealed class VolumeInfo
    {
        public string Letter, Root, Label, FileSystem, Kind;
        public ulong Total, Free;
        public bool IsCloudVirtual;
        public uint ClusterSize;

        public static List<VolumeInfo> LocalVolumes()
        {
            var list = new List<VolumeInfo>();
            uint mask = (uint)Environment.GetLogicalDrives().Length;
            foreach (var root in Environment.GetLogicalDrives())
            {
                uint type = Win32.GetDriveType(root);
                if (type != Win32.DRIVE_FIXED && type != Win32.DRIVE_REMOVABLE) continue;
                ulong avail, total, free;
                if (!Win32.GetDiskFreeSpaceEx(root, out avail, out total, out free)) continue;
                var label = new StringBuilder(261); var fs = new StringBuilder(261);
                uint serial, maxComp, flags;
                Win32.GetVolumeInformation(root, label, label.Capacity, out serial, out maxComp, out flags, fs, fs.Capacity);
                var v = new VolumeInfo
                {
                    Root = root, Letter = root.Substring(0, 2).ToUpperInvariant(), Label = label.ToString(), FileSystem = fs.ToString(),
                    Kind = type == Win32.DRIVE_FIXED ? "Fixo" : "Removível", Total = total, Free = free,
                };
                v.IsCloudVirtual = CloudVolumes.IsCloudVirtualVolume(v.Label, v.FileSystem, v.Root);
                uint spc, bps, nfc, tnc;
                if (Win32.GetDiskFreeSpace(root, out spc, out bps, out nfc, out tnc)) v.ClusterSize = spc * bps;
                list.Add(v);
            }
            return list;
        }
    }

    /// <summary>Reconhece unidades virtuais de serviços de nuvem, que não são armazenamento local.</summary>
    public static class CloudVolumes
    {
        public static Func<string, bool> IsGoogleDriveMount = _ => false;

        public static bool IsCloudVirtualVolume(string label, string fs, string root)
        {
            if (IsGoogleDriveMount(root)) return true;
            // Google Drive para computador monta a unidade com o rótulo "Google Drive".
            return string.Equals(label, "Google Drive", StringComparison.OrdinalIgnoreCase);
        }
    }
}
