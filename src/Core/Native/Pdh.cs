using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SinaisDoPC.Core.Native
{
    /// <summary>
    /// Contadores de desempenho do Windows (PDH, pdh.dll). Usa PdhAddEnglishCounter para que os
    /// nomes funcionem em qualquer idioma do Windows.
    /// </summary>
    public sealed class PdhQuery : IDisposable
    {
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern int PdhOpenQuery(string dataSource, IntPtr userData, out IntPtr query);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern int PdhAddEnglishCounter(IntPtr query, string fullCounterPath, IntPtr userData, out IntPtr counter);

        [DllImport("pdh.dll")]
        static extern int PdhCollectQueryData(IntPtr query);

        [DllImport("pdh.dll")]
        static extern int PdhCloseQuery(IntPtr query);

        [DllImport("pdh.dll")]
        static extern int PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out PDH_FMT_COUNTERVALUE value);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern int PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr itemBuffer);

        [StructLayout(LayoutKind.Explicit)]
        struct PDH_FMT_COUNTERVALUE
        {
            [FieldOffset(0)] public uint CStatus;
            [FieldOffset(8)] public double doubleValue;
            [FieldOffset(8)] public long largeValue;
        }

        const uint PDH_FMT_DOUBLE = 0x00000200;
        const uint PDH_FMT_NOCAP100 = 0x00008000;
        const int PDH_MORE_DATA = unchecked((int)0x800007D2);
        const uint PDH_CSTATUS_VALID_DATA = 0;
        const uint PDH_CSTATUS_NEW_DATA = 1;

        IntPtr _query;
        readonly object _lock = new object();

        public PdhQuery()
        {
            int r = PdhOpenQuery(null, IntPtr.Zero, out _query);
            if (r != 0) throw new InvalidOperationException("PdhOpenQuery falhou: 0x" + r.ToString("X8"));
        }

        /// <summary>Adiciona um contador; retorna IntPtr.Zero se ele não existir neste computador.</summary>
        public IntPtr Add(string englishPath)
        {
            lock (_lock)
            {
                IntPtr c;
                int r = PdhAddEnglishCounter(_query, englishPath, IntPtr.Zero, out c);
                return r == 0 ? c : IntPtr.Zero;
            }
        }

        public bool Collect()
        {
            lock (_lock) { return _query != IntPtr.Zero && PdhCollectQueryData(_query) == 0; }
        }

        public double? Value(IntPtr counter)
        {
            if (counter == IntPtr.Zero) return null;
            uint type;
            PDH_FMT_COUNTERVALUE v;
            int r = PdhGetFormattedCounterValue(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, out type, out v);
            if (r != 0 || (v.CStatus != PDH_CSTATUS_VALID_DATA && v.CStatus != PDH_CSTATUS_NEW_DATA)) return null;
            return v.doubleValue;
        }

        /// <summary>Valores de um contador com curinga (*), por instância.</summary>
        public List<KeyValuePair<string, double>> Values(IntPtr counter)
        {
            var list = new List<KeyValuePair<string, double>>();
            if (counter == IntPtr.Zero) return list;
            uint size = 0, count;
            int r = PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, out count, IntPtr.Zero);
            if (r != PDH_MORE_DATA || size == 0) return list;
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                r = PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, out count, buf);
                if (r != 0) return list;
                int itemSize = IntPtr.Size + 16; // PDH_FMT_COUNTERVALUE_ITEM_W
                for (int i = 0; i < count; i++)
                {
                    IntPtr item = buf + i * itemSize;
                    string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item));
                    uint status = (uint)Marshal.ReadInt32(item + IntPtr.Size);
                    if (status != PDH_CSTATUS_VALID_DATA && status != PDH_CSTATUS_NEW_DATA) continue;
                    double val = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item + IntPtr.Size + 8));
                    list.Add(new KeyValuePair<string, double>(name, val));
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            return list;
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_query != IntPtr.Zero) { PdhCloseQuery(_query); _query = IntPtr.Zero; }
            }
        }
    }
}
