using System;
using System.Collections.Generic;
using System.Linq;
using SinaisDoPC.Core.History;
using SinaisDoPC.Core.Monitoring;
using SinaisDoPC.Core.Settings;

namespace SinaisDoPC.Core.Alerts
{
    public sealed class Alert
    {
        public string Type, Key, Title, Text;
        public bool Warning;
        public DateTime Time = DateTime.Now;
    }

    /// <summary>
    /// Notificações com intervalo mínimo por tipo (padrão e mínimo de 10 minutos). Nenhum alerta
    /// dispara limpeza ou qualquer outra ação: alertas só informam.
    /// </summary>
    public sealed class AlertEngine
    {
        readonly AppSettings _s;
        readonly Dictionary<string, DateTime> _last = new Dictionary<string, DateTime>();
        readonly object _lock = new object();
        DateTime? _memHighSince;
        readonly Dictionary<string, int> _procHigh = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly List<Alert> _recent = new List<Alert>();
        public event Action<Alert> Raised;

        public AlertEngine(AppSettings s) { _s = s; }

        public IReadOnlyList<Alert> Recent { get { lock (_lock) return _recent.ToList(); } }

        TimeSpan Cooldown => TimeSpan.FromMinutes(Math.Max(10, _s.AlertCooldownMinutes));

        public bool Raise(Alert a)
        {
            if (!_s.NotificationsEnabled) return false;
            var k = a.Type + "|" + (a.Key ?? "");
            lock (_lock)
            {
                DateTime last;
                if (_last.TryGetValue(k, out last) && DateTime.Now - last < Cooldown) return false;
                _last[k] = DateTime.Now;
                _recent.Insert(0, a);
                if (_recent.Count > 50) _recent.RemoveAt(_recent.Count - 1);
            }
            try { Raised?.Invoke(a); } catch (Exception ex) { AppLog.Error("alerta", ex); }
            AppLog.Info("alerta", a.Title + ": " + a.Text);
            return true;
        }

        public void OnSample(Snapshot s)
        {
            if (s.MemPct > _s.MemoryAlertPct)
            {
                if (_memHighSince == null) _memHighSince = s.Time;
                else if ((s.Time - _memHighSince.Value).TotalSeconds >= _s.MemoryAlertSeconds)
                    Raise(new Alert { Type = "memoria", Title = "Memória acima de " + Fmt.Pct(_s.MemoryAlertPct), Text = "Uso de " + Fmt.Pct(s.MemPct) + " há mais de " + _s.MemoryAlertSeconds + " s (" + Fmt.Gb(s.MemUsed) + " de " + Fmt.Gb(s.MemTotal) + " GB). Veja os programas no painel (Alt+Shift+M).", Warning = true });
            }
            else _memHighSince = null;

            foreach (var d in s.Disks.Where(d => !d.IsCloudVirtual && d.Total > 0))
            {
                double freePct = 100.0 * d.Free / d.Total, freeGb = d.Free / 1073741824.0;
                if (freePct < _s.DiskFreeAlertPct || freeGb < _s.DiskFreeAlertGb)
                    Raise(new Alert { Type = "disco", Key = d.Letter, Title = "Pouco espaço em " + d.Letter, Text = Fmt.Bytes(d.Free) + " livres (" + Fmt.Pct(freePct) + "). Abra a Análise de armazenamento para ver o que está ocupando.", Warning = true });
            }
        }

        /// <summary>Chamado a cada amostra de processos (a cada minuto).</summary>
        public void OnProcesses(List<ProcStat> procs, ulong memTotal)
        {
            int needed = Math.Max(1, _s.ProcessCpuAlertSeconds / 60);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in procs)
            {
                if (p.CpuPct >= _s.ProcessCpuAlertPct)
                {
                    int n; _procHigh.TryGetValue(p.Name, out n); _procHigh[p.Name] = ++n; seen.Add(p.Name);
                    if (n >= needed) Raise(new Alert { Type = "processo-cpu", Key = p.Name, Title = p.Name + " usando muito processador", Text = Fmt.Pct(p.CpuPct) + " do processador há cerca de " + n + " min. O Sinais do PC não fecha programas.", Warning = true });
                }
                if (memTotal > 0 && p.PrivateBytes > memTotal * 0.5)
                    Raise(new Alert { Type = "processo-memoria", Key = p.Name, Title = p.Name + " usando muita memória", Text = Fmt.Bytes(p.PrivateBytes) + " (" + Fmt.Pct(100.0 * p.PrivateBytes / memTotal) + " da RAM).", Warning = true });
            }
            foreach (var k in _procHigh.Keys.ToList()) if (!seen.Contains(k)) _procHigh.Remove(k);
        }

        FreeSample _prevFree;

        public void OnInterval(GrowthInterval gi, FreeSample fs)
        {
            if (_prevFree != null)
            {
                double hours = Math.Max(1.0 / 60, (fs.Time - _prevFree.Time).TotalHours);
                foreach (var kv in fs.Free)
                {
                    long before;
                    if (!_prevFree.Free.TryGetValue(kv.Key, out before)) continue;
                    double gbPerHour = (before - kv.Value) / 1073741824.0 / hours;
                    if (gbPerHour >= _s.GrowthAlertGbPerHour)
                    {
                        var top = gi.Buckets.Where(b => b.Path.StartsWith(kv.Key, StringComparison.OrdinalIgnoreCase) && b.Delta > 0).Take(2).ToList();
                        var where = top.Count > 0 ? " Maiores aumentos observados: " + string.Join("; ", top.Select(b => b.Path + " (+" + Fmt.Bytes(b.Delta) + ")")) + "." : " As alterações observadas não explicam o aumento (pode ser área do sistema ou arquivo aberto).";
                        Raise(new Alert { Type = "crescimento", Key = kv.Key, Title = "Crescimento anormal em " + kv.Key, Text = "O espaço livre caiu " + Fmt.Bytes(before - kv.Value) + " em " + Fmt.Duration(fs.Time - _prevFree.Time) + "." + where, Warning = true });
                    }
                }
            }
            _prevFree = fs;
        }
    }
}
