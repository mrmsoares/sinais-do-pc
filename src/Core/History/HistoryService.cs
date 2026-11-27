using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using SinaisDoPC.Core.Monitoring;
using SinaisDoPC.Core.Native;
using SinaisDoPC.Core.Settings;
using SinaisDoPC.Core.Storage;

namespace SinaisDoPC.Core.History
{
    public sealed class FreeSample { public DateTime Time; public Dictionary<string, long> Free = new Dictionary<string, long>(); }

    public sealed class GrowthBucket { public string Path; public long Delta, Grown, Shrunk; public int Created, Deleted, Changed; }

    public sealed class GrowthInterval
    {
        public DateTime Start, End;
        public List<GrowthBucket> Buckets = new List<GrowthBucket>();
        public List<KeyValuePair<string, long>> BigChanges = new List<KeyValuePair<string, long>>();
        public bool Overflow;
        public int Events;
    }

    public sealed class WriteActivity { public DateTime Hour; public Dictionary<string, long> BytesByProcess = new Dictionary<string, long>(); }

    public sealed class SnapshotInfo { public string File; public string Volume; public DateTime Time; public long Used; public long Identified; }

    public sealed class SnapshotData
    {
        public string Volume; public DateTime Time; public long Used, Free, Identified;
        public Dictionary<string, long> Dirs = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, long> Categories = new Dictionary<string, long>();
        public List<KeyValuePair<string, long>> BigFiles = new List<KeyValuePair<string, long>>();
        public Dictionary<string, long> BigFileTimes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class SpaceDiff
    {
        public SnapshotData A, B;
        public long UsedDelta;
        public List<KeyValuePair<string, long>> Folders = new List<KeyValuePair<string, long>>();
        public List<KeyValuePair<string, long>> Categories = new List<KeyValuePair<string, long>>();
        public List<KeyValuePair<string, long>> NewOrGrownFiles = new List<KeyValuePair<string, long>>();
        public List<KeyValuePair<string, long>> RemovedOrShrunkFiles = new List<KeyValuePair<string, long>>();
        public long Explained => Folders.Sum(f => f.Value);
    }

    /// <summary>
    /// Rastreador histórico de consumo de disco, com registros compactos e limitados:
    /// - espaço livre por volume a cada 10 minutos;
    /// - crescimento por pasta, a partir das alterações observadas pelo sistema de arquivos
    ///   (FileSystemWatcher), medindo o tamanho real dos arquivos alterados;
    /// - atividade de gravação por processo (contadores do Windows), registrada à parte porque
    ///   gravar não é o mesmo que ocupar espaço;
    /// - instantâneos compactos de cada varredura completa, para comparar dois períodos.
    /// </summary>
    public sealed class HistoryService : IDisposable
    {
        readonly AppSettings _settings;
        readonly string _dir;
        Timer _timer, _writeTimer;
        readonly List<FileSystemWatcher> _watchers = new List<FileSystemWatcher>();
        readonly ConcurrentDictionary<string, byte> _changed = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        readonly ConcurrentDictionary<string, byte> _created = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        readonly ConcurrentDictionary<string, byte> _deleted = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, long> _knownSizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        readonly Queue<string> _knownOrder = new Queue<string>();
        int _events;
        volatile bool _overflow;
        DateTime _intervalStart = DateTime.Now;
        readonly ProcessSampler _writeSampler = new ProcessSampler();
        readonly Dictionary<string, long> _writeAcc = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        DateTime _writeHour;
        const int MaxTracked = 200000, MaxKnown = 300000;
        public event Action<GrowthInterval, FreeSample> IntervalRecorded;
        public event Action<List<ProcStat>> ProcessesSampled;
        public bool EmergencyMode { get; private set; }

        public HistoryService(AppSettings settings, string dir = null)
        {
            _settings = settings;
            _dir = dir ?? AppPaths.HistoryDir;
            Directory.CreateDirectory(_dir);
        }

        public void Start()
        {
            if (_settings.TrackFileChanges) StartWatchers();
            _timer = new Timer(_ => SafeTick(), null, TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(10));
            _writeHour = Hour(DateTime.Now);
            _writeSampler.Sample(Environment.ProcessorCount);
            _writeTimer = new Timer(_ => SafeWriteTick(), null, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60));
        }

        static DateTime Hour(DateTime t) => new DateTime(t.Year, t.Month, t.Day, t.Hour, 0, 0);

        void StartWatchers()
        {
            foreach (var v in VolumeInfo.LocalVolumes().Where(v => v.Kind == "Fixo" && !v.IsCloudVirtual))
            {
                try
                {
                    var w = new FileSystemWatcher(v.Root)
                    {
                        IncludeSubdirectories = true,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
                        InternalBufferSize = 64 * 1024,
                    };
                    w.Created += (s, e) => Track(e.FullPath, _created);
                    w.Changed += (s, e) => Track(e.FullPath, _changed);
                    w.Deleted += (s, e) => Track(e.FullPath, _deleted);
                    w.Renamed += (s, e) => { Track(e.OldFullPath, _deleted); Track(e.FullPath, _created); };
                    w.Error += (s, e) => _overflow = true; // buffer cheio: parte dos eventos foi perdida
                    w.EnableRaisingEvents = true;
                    _watchers.Add(w);
                }
                catch (Exception ex) { AppLog.Error("historico", ex); }
            }
        }

        static readonly string OwnDir = AppPaths.Root;

        void Track(string path, ConcurrentDictionary<string, byte> set)
        {
            Interlocked.Increment(ref _events);
            if (path.StartsWith(OwnDir, StringComparison.OrdinalIgnoreCase)) return;
            if (set.Count >= MaxTracked) { _overflow = true; return; }
            set.TryAdd(path, 0);
        }

        void SafeTick() { try { Tick(); } catch (Exception ex) { AppLog.Error("historico", ex); } }

        void Tick()
        {
            var sample = new FreeSample { Time = DateTime.Now };
            var vols = VolumeInfo.LocalVolumes().Where(v => !v.IsCloudVirtual).ToList();
            foreach (var v in vols) sample.Free[v.Letter] = (long)v.Free;
            EmergencyMode = vols.Any(v => v.Kind == "Fixo" && v.Free < _settings.EmergencyFreeGb * 1073741824.0);
            AppendLine("livre-" + DateTime.Now.ToString("yyyy-MM") + ".jsonl", new Dictionary<string, object> { ["t"] = sample.Time, ["livre"] = sample.Free.ToDictionary(k => k.Key, k => (object)k.Value) });

            var interval = DrainChanges();
            if (interval.Buckets.Count > 0 || interval.Overflow)
            {
                AppendLine("crescimento-" + DateTime.Now.ToString("yyyy-MM") + ".jsonl", new Dictionary<string, object>
                {
                    ["inicio"] = interval.Start, ["fim"] = interval.End, ["eventos"] = interval.Events, ["perdidos"] = interval.Overflow,
                    ["pastas"] = interval.Buckets.Take(40).Select(b => (object)new Dictionary<string, object> { ["p"] = b.Path, ["d"] = b.Delta, ["c"] = b.Created, ["x"] = b.Deleted, ["m"] = b.Changed }).ToList(),
                    ["arquivos"] = interval.BigChanges.Take(20).Select(b => (object)new Dictionary<string, object> { ["p"] = b.Key, ["d"] = b.Value }).ToList(),
                });
            }
            Prune();
            IntervalRecorded?.Invoke(interval, sample);
        }

        /// <summary>Mede o tamanho atual dos arquivos alterados e agrega a variação por pasta.</summary>
        GrowthInterval DrainChanges()
        {
            var gi = new GrowthInterval { Start = _intervalStart, End = DateTime.Now, Overflow = _overflow, Events = Interlocked.Exchange(ref _events, 0) };
            _intervalStart = gi.End; _overflow = false;
            var buckets = new Dictionary<string, GrowthBucket>(StringComparer.OrdinalIgnoreCase);
            var big = new List<KeyValuePair<string, long>>();
            void Add(string path, long delta, int created, int deleted, int changed)
            {
                var key = BucketOf(path);
                GrowthBucket b;
                if (!buckets.TryGetValue(key, out b)) buckets[key] = b = new GrowthBucket { Path = key };
                b.Delta += delta; if (delta > 0) b.Grown += delta; else b.Shrunk -= delta;
                b.Created += created; b.Deleted += deleted; b.Changed += changed;
                if (Math.Abs(delta) >= 50L << 20) big.Add(new KeyValuePair<string, long>(path, delta));
            }
            foreach (var p in Take(_deleted))
            {
                long old;
                lock (_knownSizes) { if (!_knownSizes.TryGetValue(p, out old)) old = -1; else _knownSizes.Remove(p); }
                if (Exists(p)) continue;
                if (old > 0) Add(p, -old, 0, 1, 0); else Add(p, 0, 0, 1, 0);
            }
            foreach (var p in Take(_created).Concat(Take(_changed)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                long size = SizeOf(p);
                if (size < 0) continue; // pasta ou arquivo que já não existe
                long old;
                bool known;
                lock (_knownSizes)
                {
                    known = _knownSizes.TryGetValue(p, out old);
                    if (!known) { _knownOrder.Enqueue(p); if (_knownOrder.Count > MaxKnown) _knownSizes.Remove(_knownOrder.Dequeue()); }
                    _knownSizes[p] = size;
                }
                if (known) { if (size != old) Add(p, size - old, 0, 0, 1); }
                else Add(p, size, 1, 0, 0); // primeiro registro: arquivo novo ou visto pela primeira vez
            }
            gi.Buckets = buckets.Values.Where(b => b.Delta != 0 || b.Created + b.Deleted > 0).OrderByDescending(b => Math.Abs(b.Delta)).ToList();
            gi.BigChanges = big.OrderByDescending(x => Math.Abs(x.Value)).ToList();
            return gi;
        }

        static List<string> Take(ConcurrentDictionary<string, byte> set)
        {
            var keys = set.Keys.ToList();
            foreach (var k in keys) { byte b; set.TryRemove(k, out b); }
            return keys;
        }

        static bool Exists(string p) => Win32.GetFileAttributes(Win32.LongPath(p)) != Win32.INVALID_FILE_ATTRIBUTES;

        static long SizeOf(string p)
        {
            Win32.WIN32_FILE_ATTRIBUTE_DATA d;
            if (!Win32.GetFileAttributesEx(Win32.LongPath(p), 0, out d)) return -1;
            if ((d.dwFileAttributes & Win32.FILE_ATTRIBUTE_DIRECTORY) != 0) return -1;
            return ((long)d.nFileSizeHigh << 32) | d.nFileSizeLow;
        }

        /// <summary>Agrupamento: até 5 níveis dentro do perfil do usuário, 3 níveis fora dele.</summary>
        public static string BucketOf(string path)
        {
            var parts = path.Split('\\');
            var users = Path.GetDirectoryName(PathUtil.UserProfile) ?? @"C:\Users";
            int depth = path.StartsWith(users + "\\", StringComparison.OrdinalIgnoreCase) ? 6 : 3;
            if (parts.Length - 1 <= depth) depth = Math.Max(1, parts.Length - 1);
            return string.Join("\\", parts.Take(depth));
        }

        void SafeWriteTick()
        {
            try
            {
                var procs = _writeSampler.Sample(Environment.ProcessorCount);
                try { ProcessesSampled?.Invoke(procs); } catch (Exception ex) { AppLog.Error("alerta", ex); }
                foreach (var p in procs)
                {
                    if (p.WriteBps <= 0) continue;
                    long bytes = (long)(p.WriteBps * 60);
                    long cur; _writeAcc.TryGetValue(p.Name, out cur); _writeAcc[p.Name] = cur + bytes;
                }
                var h = Hour(DateTime.Now);
                if (h != _writeHour)
                {
                    var top = _writeAcc.OrderByDescending(k => k.Value).Take(15).ToDictionary(k => k.Key, k => (object)k.Value);
                    AppendLine("gravacao-" + _writeHour.ToString("yyyy-MM") + ".jsonl", new Dictionary<string, object> { ["hora"] = _writeHour, ["processos"] = top });
                    _writeAcc.Clear();
                    _writeHour = h;
                }
            }
            catch (Exception ex) { AppLog.Error("gravacao", ex); }
        }

        /// <summary>Gravação acumulada na hora corrente (ainda não registrada).</summary>
        public Dictionary<string, long> CurrentHourWrites() => new Dictionary<string, long>(_writeAcc);

        readonly object _fileLock = new object();
        void AppendLine(string file, Dictionary<string, object> rec)
        {
            if (EmergencyMode && !file.StartsWith("livre-")) return; // em espaço crítico, só o mínimo
            lock (_fileLock) File.AppendAllText(Path.Combine(_dir, file), Json.Serialize(rec) + "\n", Encoding.UTF8);
        }

        /// <summary>Retenção e limite de tamanho dos registros do próprio aplicativo.</summary>
        void Prune()
        {
            var files = new DirectoryInfo(_dir).GetFiles().Concat(new DirectoryInfo(AppPaths.SnapshotsDir).GetFiles()).OrderBy(f => f.LastWriteTime).ToList();
            var limit = DateTime.Now.AddDays(-Math.Max(7, _settings.HistoryRetentionDays) - 31);
            foreach (var f in files.Where(f => f.LastWriteTime < limit).ToList()) { try { f.Delete(); files.Remove(f); } catch { } }
            long max = Math.Max(5, _settings.HistoryMaxMb) * 1048576L;
            long total = files.Sum(f => f.Length);
            foreach (var f in files.ToList())
            {
                if (total <= max) break;
                if (f.LastWriteTime > DateTime.Now.AddDays(-1)) break; // nunca o registro do dia corrente
                try { total -= f.Length; f.Delete(); } catch { }
            }
        }

        // ------------------------ Leitura ------------------------

        IEnumerable<Dictionary<string, object>> ReadLines(string prefix, DateTime since)
        {
            foreach (var f in Directory.GetFiles(_dir, prefix + "*.jsonl").OrderBy(x => x))
            {
                string[] lines;
                try
                {
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var sr = new StreamReader(fs, Encoding.UTF8)) lines = sr.ReadToEnd().Split('\n');
                }
                catch { continue; }
                foreach (var l in lines)
                {
                    if (string.IsNullOrWhiteSpace(l)) continue;
                    Dictionary<string, object> d;
                    try { d = Json.ParseObject(l); } catch { continue; }
                    yield return d;
                }
            }
        }

        static DateTime D(string s) { DateTime d; return DateTime.TryParse(s, null, System.Globalization.DateTimeStyles.RoundtripKind, out d) ? d : DateTime.MinValue; }

        public List<FreeSample> FreeSamples(TimeSpan span)
        {
            var since = DateTime.Now - span;
            var list = new List<FreeSample>();
            foreach (var d in ReadLines("livre-", since))
            {
                var t = D(d.Str("t"));
                if (t < since) continue;
                var s = new FreeSample { Time = t };
                var o = d.Obj("livre");
                if (o != null) foreach (var kv in o) s.Free[kv.Key] = (long)Convert.ToDouble(kv.Value);
                list.Add(s);
            }
            return list.OrderBy(x => x.Time).ToList();
        }

        public List<GrowthBucket> Growth(TimeSpan span, out bool partial, out int intervals)
        {
            var since = DateTime.Now - span;
            var agg = new Dictionary<string, GrowthBucket>(StringComparer.OrdinalIgnoreCase);
            partial = false; intervals = 0;
            foreach (var d in ReadLines("crescimento-", since))
            {
                if (D(d.Str("fim")) < since) continue;
                intervals++;
                if (d.Bool("perdidos")) partial = true;
                foreach (var o in d.Arr("pastas") ?? new List<object>())
                {
                    var b = o as Dictionary<string, object>;
                    var p = b.Str("p");
                    GrowthBucket g;
                    if (!agg.TryGetValue(p, out g)) agg[p] = g = new GrowthBucket { Path = p };
                    long delta = (long)b.Num("d");
                    g.Delta += delta; if (delta > 0) g.Grown += delta; else g.Shrunk -= delta;
                    g.Created += (int)b.Num("c"); g.Deleted += (int)b.Num("x"); g.Changed += (int)b.Num("m");
                }
            }
            return agg.Values.OrderByDescending(g => g.Delta).ToList();
        }

        public List<KeyValuePair<string, long>> BigFileChanges(TimeSpan span)
        {
            var since = DateTime.Now - span;
            var list = new List<KeyValuePair<string, long>>();
            foreach (var d in ReadLines("crescimento-", since))
            {
                if (D(d.Str("fim")) < since) continue;
                foreach (var o in d.Arr("arquivos") ?? new List<object>())
                {
                    var b = o as Dictionary<string, object>;
                    list.Add(new KeyValuePair<string, long>(b.Str("p"), (long)b.Num("d")));
                }
            }
            return list.GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase).Select(g => new KeyValuePair<string, long>(g.Key, g.Sum(x => x.Value))).OrderByDescending(x => x.Value).ToList();
        }

        public Dictionary<string, long> Writes(TimeSpan span)
        {
            var since = DateTime.Now - span;
            var agg = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in ReadLines("gravacao-", since))
            {
                if (D(d.Str("hora")) < since.AddHours(-1)) continue;
                var o = d.Obj("processos");
                if (o != null) foreach (var kv in o) { long c; agg.TryGetValue(kv.Key, out c); agg[kv.Key] = c + (long)Convert.ToDouble(kv.Value); }
            }
            foreach (var kv in _writeAcc) { long c; agg.TryGetValue(kv.Key, out c); agg[kv.Key] = c + kv.Value; }
            return agg;
        }

        // ------------------------ Instantâneos de varredura ------------------------

        public void SaveSnapshot(ScanSession s)
        {
            var r = s.Result;
            if (!r.IsVolumeRoot || r.Cancelled || EmergencyMode) return;
            var dirs = new Dictionary<string, object>();
            foreach (var n in r.AllDirs())
            {
                if (n.Alloc < (64L << 20)) continue;
                int depth = 0; for (var x = n.Parent; x != null; x = x.Parent) depth++;
                if (depth > 7) continue;
                dirs[n.FullPath] = n.Alloc;
            }
            var data = new Dictionary<string, object>
            {
                ["volume"] = r.RootPath.Substring(0, 2), ["data"] = r.Finished,
                ["ocupado"] = s.Reconciliation.VolumeUsed, ["livre"] = r.Volume != null ? (long)r.Volume.Free : 0, ["identificado"] = r.Root.Alloc,
                ["pastas"] = dirs,
                ["categorias"] = r.ByCategory().ToDictionary(k => k.Key.ToString(), k => (object)k.Value.Alloc),
                ["arquivos"] = r.BigFiles.Take(400).Select(f => (object)new Dictionary<string, object> { ["p"] = f.FullPath, ["a"] = f.Alloc, ["m"] = f.Modified }).ToList(),
            };
            var file = Path.Combine(AppPaths.SnapshotsDir, r.RootPath.Substring(0, 1) + "-" + r.Finished.ToString("yyyyMMdd-HHmmss") + ".json.gz");
            using (var fs = File.Create(file))
            using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
            {
                var b = Encoding.UTF8.GetBytes(Json.Serialize(data));
                gz.Write(b, 0, b.Length);
            }
            AppLog.Info("historico", "Instantâneo salvo: " + file);
        }

        public List<SnapshotInfo> Snapshots()
        {
            var list = new List<SnapshotInfo>();
            foreach (var f in Directory.GetFiles(AppPaths.SnapshotsDir, "*.json.gz"))
            {
                var name = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(f));
                var parts = name.Split(new[] { '-' }, 2);
                DateTime t;
                if (parts.Length == 2 && DateTime.TryParseExact(parts[1], "yyyyMMdd-HHmmss", null, System.Globalization.DateTimeStyles.None, out t))
                    list.Add(new SnapshotInfo { File = f, Volume = parts[0] + ":", Time = t });
            }
            return list.OrderByDescending(x => x.Time).ToList();
        }

        public static SnapshotData Load(string file)
        {
            string json;
            using (var fs = File.OpenRead(file))
            using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            using (var sr = new StreamReader(gz, Encoding.UTF8)) json = sr.ReadToEnd();
            var d = Json.ParseObject(json);
            var s = new SnapshotData { Volume = d.Str("volume"), Time = D(d.Str("data")), Used = (long)d.Num("ocupado"), Free = (long)d.Num("livre"), Identified = (long)d.Num("identificado") };
            foreach (var kv in d.Obj("pastas") ?? new Dictionary<string, object>()) s.Dirs[kv.Key] = (long)Convert.ToDouble(kv.Value);
            foreach (var kv in d.Obj("categorias") ?? new Dictionary<string, object>()) s.Categories[kv.Key] = (long)Convert.ToDouble(kv.Value);
            foreach (var o in d.Arr("arquivos") ?? new List<object>())
            {
                var f = o as Dictionary<string, object>;
                s.BigFiles.Add(new KeyValuePair<string, long>(f.Str("p"), (long)f.Num("a")));
                s.BigFileTimes[f.Str("p")] = (long)f.Num("m");
            }
            return s;
        }

        /// <summary>
        /// "Para onde foi meu espaço?": compara dois instantâneos. A variação de cada pasta é atribuída
        /// ao nível mais profundo que concentra a mudança (evita contar pai e filho duas vezes).
        /// </summary>
        public static SpaceDiff Compare(SnapshotData a, SnapshotData b)
        {
            var diff = new SpaceDiff { A = a, B = b, UsedDelta = b.Used - a.Used };
            var all = new HashSet<string>(a.Dirs.Keys.Concat(b.Dirs.Keys), StringComparer.OrdinalIgnoreCase);
            var delta = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in all)
            {
                long x, y; a.Dirs.TryGetValue(p, out x); b.Dirs.TryGetValue(p, out y);
                if (x != y) delta[p] = y - x;
            }
            // Pastas abaixo do limite do instantâneo não aparecem; por isso só se mantém uma pasta se a
            // soma dos filhos com variação não explicar a maior parte da variação dela.
            var keep = new List<KeyValuePair<string, long>>();
            foreach (var kv in delta.OrderByDescending(k => k.Key.Length))
            {
                long childSum = delta.Where(c => c.Key.Length > kv.Key.Length && c.Key.StartsWith(kv.Key + "\\", StringComparison.OrdinalIgnoreCase)
                    && c.Key.IndexOf('\\', kv.Key.Length + 1) < 0).Sum(c => c.Value);
                long own = kv.Value - childSum;
                if (Math.Abs(own) >= (128L << 20)) keep.Add(new KeyValuePair<string, long>(kv.Key, own));
            }
            diff.Folders = keep.OrderByDescending(k => k.Value).ToList();
            foreach (var c in new HashSet<string>(a.Categories.Keys.Concat(b.Categories.Keys)))
            {
                long x, y; a.Categories.TryGetValue(c, out x); b.Categories.TryGetValue(c, out y);
                if (x != y) diff.Categories.Add(new KeyValuePair<string, long>(c, y - x));
            }
            diff.Categories = diff.Categories.OrderByDescending(k => k.Value).ToList();
            var fa = a.BigFiles.GroupBy(f => f.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.OrdinalIgnoreCase);
            var fb = b.BigFiles.GroupBy(f => f.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.OrdinalIgnoreCase);
            foreach (var kv in fb) { long old; if (!fa.TryGetValue(kv.Key, out old) || kv.Value > old) diff.NewOrGrownFiles.Add(new KeyValuePair<string, long>(kv.Key, kv.Value - (fa.ContainsKey(kv.Key) ? old : 0))); }
            foreach (var kv in fa) { long nw; if (!fb.TryGetValue(kv.Key, out nw) || nw < kv.Value) diff.RemovedOrShrunkFiles.Add(new KeyValuePair<string, long>(kv.Key, (fb.ContainsKey(kv.Key) ? nw : 0) - kv.Value)); }
            diff.NewOrGrownFiles = diff.NewOrGrownFiles.OrderByDescending(x => x.Value).Take(50).ToList();
            diff.RemovedOrShrunkFiles = diff.RemovedOrShrunkFiles.OrderBy(x => x.Value).Take(50).ToList();
            return diff;
        }

        public void Dispose()
        {
            _timer?.Dispose(); _writeTimer?.Dispose();
            foreach (var w in _watchers) { w.EnableRaisingEvents = false; w.Dispose(); }
        }
    }
}
