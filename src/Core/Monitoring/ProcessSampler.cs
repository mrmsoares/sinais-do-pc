using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using SinaisDoPC.Core.Native;

namespace SinaisDoPC.Core.Monitoring
{
    /// <summary>
    /// Lê todos os processos numa única chamada (NtQuerySystemInformation/SystemProcessInformation),
    /// sem abrir identificadores de processo. Calcula CPU, memória privada e E/S por diferença
    /// entre amostras e agrupa pelo nome do executável.
    /// </summary>
    public sealed class ProcessSampler
    {
        struct Raw
        {
            public long Cpu100ns;
            public long ReadBytes, WriteBytes;
        }

        Dictionary<long, Raw> _prev = new Dictionary<long, Raw>();
        long _prevTicks;
        IntPtr _buf = IntPtr.Zero;
        int _bufSize = 1 << 20;
        readonly object _lock = new object();

        // Deslocamentos de SYSTEM_PROCESS_INFORMATION em processos de 64 bits.
        const int OFF_NEXT = 0, OFF_CREATE = 32, OFF_USER = 40, OFF_KERNEL = 48, OFF_NAME_LEN = 56, OFF_NAME_BUF = 64,
                  OFF_PID = 80, OFF_PRIVATE_WS = 8, OFF_READ_XFER = 232, OFF_WRITE_XFER = 240;

        public List<ProcStat> Sample(int logicalProcessors)
        {
            lock (_lock)
            {
                if (IntPtr.Size != 8) return new List<ProcStat>();
                if (_buf == IntPtr.Zero) _buf = Marshal.AllocHGlobal(_bufSize);
                int needed, status;
                while ((status = Win32.NtQuerySystemInformation(Win32.SystemProcessInformation, _buf, _bufSize, out needed)) == Win32.STATUS_INFO_LENGTH_MISMATCH)
                {
                    Marshal.FreeHGlobal(_buf);
                    _bufSize = Math.Max(_bufSize * 2, needed + 65536);
                    _buf = Marshal.AllocHGlobal(_bufSize);
                }
                if (status != 0) return new List<ProcStat>();

                long now = Stopwatch.GetTimestamp();
                double elapsed100ns = _prevTicks == 0 ? 0 : (now - _prevTicks) * 1e7 / Stopwatch.Frequency;
                double elapsedSec = elapsed100ns / 1e7;
                var cur = new Dictionary<long, Raw>(_prev.Count + 16);
                var groups = new Dictionary<string, ProcStat>(StringComparer.OrdinalIgnoreCase);

                int offset = 0;
                while (true)
                {
                    IntPtr p = _buf + offset;
                    long pid = Marshal.ReadInt64(p, OFF_PID);
                    long create = Marshal.ReadInt64(p, OFF_CREATE);
                    int nameLen = Marshal.ReadInt16(p, OFF_NAME_LEN) & 0xFFFF;
                    IntPtr nameBuf = Marshal.ReadIntPtr(p, OFF_NAME_BUF);
                    string name = pid == 0 ? "Processo Ocioso do Sistema" : (nameBuf != IntPtr.Zero && nameLen > 0 ? Marshal.PtrToStringUni(nameBuf, nameLen / 2) : "System");
                    var raw = new Raw
                    {
                        Cpu100ns = Marshal.ReadInt64(p, OFF_USER) + Marshal.ReadInt64(p, OFF_KERNEL),
                        ReadBytes = Marshal.ReadInt64(p, OFF_READ_XFER),
                        WriteBytes = Marshal.ReadInt64(p, OFF_WRITE_XFER),
                    };
                    long privateWs = Marshal.ReadInt64(p, OFF_PRIVATE_WS);
                    long key = pid ^ (create << 20);
                    cur[key] = raw;

                    if (pid != 0)
                    {
                        ProcStat g;
                        if (!groups.TryGetValue(name, out g)) { g = new ProcStat { Name = name }; groups[name] = g; }
                        g.Count++;
                        g.PrivateBytes += (ulong)Math.Max(0, privateWs);
                        g.WriteBytesTotal += (ulong)Math.Max(0, raw.WriteBytes);
                        Raw old;
                        if (elapsed100ns > 0 && _prev.TryGetValue(key, out old))
                        {
                            g.CpuPct += 100.0 * Math.Max(0, raw.Cpu100ns - old.Cpu100ns) / (elapsed100ns * Math.Max(1, logicalProcessors));
                            double io = Math.Max(0, raw.ReadBytes - old.ReadBytes) + Math.Max(0, raw.WriteBytes - old.WriteBytes);
                            g.IoBps += io / elapsedSec;
                            g.WriteBps += Math.Max(0, raw.WriteBytes - old.WriteBytes) / elapsedSec;
                        }
                    }
                    int next = Marshal.ReadInt32(p, OFF_NEXT);
                    if (next == 0) break;
                    offset += next;
                }
                _prev = cur;
                _prevTicks = now;
                foreach (var g in groups.Values) g.CpuPct = Math.Min(100, g.CpuPct);
                return groups.Values.ToList();
            }
        }
    }
}
