using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SinaisDoPC.Core.Safety
{
    /// <summary>Uma operação registrada no histórico de auditoria.</summary>
    public sealed class AuditOperation
    {
        public string Id, Method, Status;
        public DateTime Started, Finished;
        public int Planned, Done, Skipped, Failed;
        public long PlannedBytes, FreedBytes;
        public List<string> Rules = new List<string>();
        public List<Dictionary<string, object>> Items = new List<Dictionary<string, object>>();
        public string QuarantineDir;
        public Dictionary<string, object> VolumeFree;
        public bool Restorable => Method == "Quarantine" || Method == "RecycleBin";
    }

    /// <summary>
    /// Histórico de auditoria em JSON Lines (um arquivo por mês em %LOCALAPPDATA%\SinaisDoPC\auditoria).
    /// Cada operação grava "inicio" antes de tocar em qualquer arquivo, uma linha por item logo após cada
    /// operação e "fim" ao terminar. Uma operação sem "fim" é identificada como interrompida.
    /// O próprio aplicativo nunca apaga este histórico.
    /// </summary>
    public sealed class AuditLog
    {
        readonly string _dir;
        readonly object _lock = new object();
        public AuditLog(string dir = null) { _dir = dir ?? AppPaths.AuditDir; Directory.CreateDirectory(_dir); }

        string FileFor(DateTime t) => Path.Combine(_dir, t.ToString("yyyy-MM") + ".jsonl");

        void Append(Dictionary<string, object> rec)
        {
            lock (_lock)
            {
                var line = Json.Serialize(rec) + "\n";
                using (var fs = new FileStream(FileFor(DateTime.Now), FileMode.Append, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough))
                {
                    var b = Encoding.UTF8.GetBytes(line);
                    fs.Write(b, 0, b.Length);
                    fs.Flush(true);
                }
            }
        }

        public void Begin(CleanupReport r, int count, long bytes, IEnumerable<string> rules)
        {
            Append(new Dictionary<string, object>
            {
                ["tipo"] = "inicio", ["op"] = r.OperationId, ["data"] = r.Started, ["metodo"] = r.Method.ToString(),
                ["itens"] = count, ["bytes"] = bytes, ["regras"] = rules.ToList(), ["quarentena"] = r.QuarantineDir,
                ["livreAntes"] = r.VolumeFreeBefore.ToDictionary(k => k.Key, v => (object)v.Value),
            });
        }

        public void Item(string op, ItemResult it, CleanupMethod method)
        {
            Append(new Dictionary<string, object>
            {
                ["tipo"] = "item", ["op"] = op, ["data"] = DateTime.Now, ["caminho"] = it.Path, ["regra"] = it.RuleId, ["tamanho"] = it.Size,
                ["resultado"] = it.Result.Outcome.ToString(), ["motivo"] = it.Result.Reason, ["liberado"] = it.Result.FreedBytes,
                ["quarentena"] = it.Result.QuarantinePath, ["sha256"] = it.Result.Sha256,
                ["restauravel"] = it.Result.Outcome == OpOutcome.Done && method != CleanupMethod.PermanentDelete,
            });
        }

        public void Manifest(string op, string qdir, string original, string dest, string sha, long size)
        {
            // Manifesto também gravado ao lado da quarentena (útil se o histórico local se perder).
            var rec = new Dictionary<string, object> { ["tipo"] = "manifesto", ["op"] = op, ["data"] = DateTime.Now, ["original"] = original, ["copia"] = dest, ["sha256"] = sha, ["tamanho"] = size };
            var line = Json.Serialize(rec) + "\n";
            using (var fs = new FileStream(Path.Combine(qdir, "manifesto.jsonl"), FileMode.Append, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough))
            {
                var b = Encoding.UTF8.GetBytes(line);
                fs.Write(b, 0, b.Length);
                fs.Flush(true);
            }
            Append(rec);
        }

        public void End(CleanupReport r)
        {
            Append(new Dictionary<string, object>
            {
                ["tipo"] = "fim", ["op"] = r.OperationId, ["data"] = r.Finished, ["concluidos"] = r.Done, ["ignorados"] = r.Skipped, ["falhas"] = r.Failed,
                ["liberado"] = r.FreedBytes, ["cancelada"] = r.Cancelled,
                ["livreDepois"] = r.VolumeFreeAfter.ToDictionary(k => k.Key, v => (object)v.Value),
            });
        }

        public void Note(string op, string kind, string text)
        {
            Append(new Dictionary<string, object> { ["tipo"] = kind, ["op"] = op, ["data"] = DateTime.Now, ["texto"] = text });
        }

        /// <summary>Lê todas as operações (mais recentes primeiro).</summary>
        public List<AuditOperation> ReadAll()
        {
            var ops = new Dictionary<string, AuditOperation>();
            foreach (var f in Directory.GetFiles(_dir, "*.jsonl").OrderBy(x => x))
            {
                string[] lines;
                try
                {
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var sr = new StreamReader(fs, Encoding.UTF8))
                        lines = sr.ReadToEnd().Split('\n');
                }
                catch { continue; }
                foreach (var l in lines)
                {
                    if (string.IsNullOrWhiteSpace(l)) continue;
                    Dictionary<string, object> d;
                    try { d = Json.ParseObject(l); } catch { continue; } // linha truncada por desligamento abrupto
                    var id = d.Str("op");
                    if (id == null) continue;
                    AuditOperation op;
                    if (!ops.TryGetValue(id, out op)) ops[id] = op = new AuditOperation { Id = id, Status = "interrompida" };
                    switch (d.Str("tipo"))
                    {
                        case "inicio":
                            op.Started = ParseDate(d.Str("data")); op.Method = d.Str("metodo"); op.Planned = (int)d.Num("itens"); op.PlannedBytes = (long)d.Num("bytes");
                            op.QuarantineDir = d.Str("quarentena");
                            op.Rules = d.Arr("regras")?.OfType<string>().ToList() ?? new List<string>();
                            break;
                        case "item": op.Items.Add(d); break;
                        case "fim":
                            op.Finished = ParseDate(d.Str("data")); op.Done = (int)d.Num("concluidos"); op.Skipped = (int)d.Num("ignorados"); op.Failed = (int)d.Num("falhas");
                            op.FreedBytes = (long)d.Num("liberado"); op.Status = d.Bool("cancelada") ? "cancelada" : "concluída";
                            op.VolumeFree = d.Obj("livreDepois");
                            break;
                        case "restauracao": op.Items.Add(d); break;
                    }
                }
            }
            foreach (var op in ops.Values.Where(o => o.Status == "interrompida"))
            {
                op.Done = op.Items.Count(i => i.Str("resultado") == "Done");
                op.Skipped = op.Items.Count(i => i.Str("resultado") == "Skipped");
                op.Failed = op.Items.Count(i => i.Str("resultado") == "Failed");
                op.FreedBytes = op.Items.Where(i => i.Str("resultado") == "Done").Sum(i => (long)i.Num("liberado"));
            }
            return ops.Values.OrderByDescending(o => o.Started).ToList();
        }

        static DateTime ParseDate(string s) { DateTime d; return DateTime.TryParse(s, null, System.Globalization.DateTimeStyles.RoundtripKind, out d) ? d : DateTime.MinValue; }

        /// <summary>
        /// Após um encerramento inesperado: para cada operação interrompida, confere o estado real
        /// de cada item planejado com quarentena (original ainda existe? cópia existe?) e registra.
        /// Nada é apagado nem movido nesta verificação.
        /// </summary>
        public List<string> RecoverInterrupted()
        {
            var notes = new List<string>();
            foreach (var op in ReadAll().Where(o => o.Status == "interrompida" && o.Started > DateTime.MinValue))
            {
                var msg = "Operação " + op.Id + " (" + op.Method + ") foi interrompida após " + op.Items.Count + " de " + op.Planned + " itens. Os itens não processados não foram tocados.";
                if (op.Method == "Quarantine" && op.QuarantineDir != null && Directory.Exists(op.QuarantineDir))
                {
                    var man = Path.Combine(op.QuarantineDir, "manifesto.jsonl");
                    if (File.Exists(man))
                    {
                        foreach (var l in File.ReadAllLines(man))
                        {
                            Dictionary<string, object> d;
                            try { d = Json.ParseObject(l); } catch { continue; }
                            var orig = d.Str("original"); var copy = d.Str("copia");
                            bool o = File.Exists(orig), c = File.Exists(copy);
                            if (o && c) msg += " " + orig + ": original e cópia existem (a cópia extra pode ser descartada depois de conferida).";
                            else if (!o && !c) msg += " ATENÇÃO: " + orig + " não está no original nem na quarentena.";
                        }
                    }
                }
                Note(op.Id, "recuperacao", msg);
                Append(new Dictionary<string, object> { ["tipo"] = "fim", ["op"] = op.Id, ["data"] = DateTime.Now, ["concluidos"] = op.Done, ["ignorados"] = op.Skipped, ["falhas"] = op.Failed, ["liberado"] = op.FreedBytes, ["cancelada"] = true, ["livreDepois"] = new Dictionary<string, object>() });
                notes.Add(msg);
            }
            return notes;
        }

        public void LogRestore(string op, string original, OpResult r)
        {
            Append(new Dictionary<string, object> { ["tipo"] = "restauracao", ["op"] = op, ["data"] = DateTime.Now, ["caminho"] = original, ["resultado"] = r.Outcome.ToString(), ["motivo"] = r.Reason });
        }
    }
}
