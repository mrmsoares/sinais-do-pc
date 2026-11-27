using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SinaisDoPC.Core.Safety;

namespace SinaisDoPC.Core.Cloud
{
    /// <summary>Testes do assistente de migração com falhas simuladas (sem rede e sem a conta Google real).</summary>
    public static class MigrationSelfTest
    {
        sealed class FaultyTarget : IMigrationTarget
        {
            readonly LocalTarget _inner;
            public long Free = long.MaxValue / 4;
            public long FailAfterBytes = -1; // simula disco cheio durante a escrita
            public FaultyTarget(string root) { _inner = new LocalTarget(root); }
            public long StagingFree() => Free;
            public Stream CreateNew(string path) => FailAfterBytes < 0 ? _inner.CreateNew(path) : new FullStream(_inner.CreateNew(path), FailAfterBytes);
            public bool Exists(string path) => _inner.Exists(path);
            public Stream OpenRead(string path) => _inner.OpenRead(path);
            public void Rename(string a, string b) => _inner.Rename(a, b);
            public void RemoveOwnPartial(string p) => _inner.RemoveOwnPartial(p);
        }

        sealed class FullStream : Stream
        {
            readonly Stream _s; long _left;
            public FullStream(Stream s, long limit) { _s = s; _left = limit; }
            public override void Write(byte[] b, int o, int c)
            {
                if (c > _left) throw new IOException("Não há espaço suficiente no disco.", unchecked((int)0x80070070));
                _left -= c; _s.Write(b, o, c);
            }
            public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
            public override long Length => _s.Length; public override long Position { get => _s.Position; set => throw new NotSupportedException(); }
            public override void Flush() => _s.Flush();
            public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
            public override long Seek(long o, SeekOrigin so) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();
            protected override void Dispose(bool d) { if (d) _s.Dispose(); base.Dispose(d); }
        }

        sealed class FakeVerifier : ICloudVerifier
        {
            public Func<MigItem, CloudCheck> Answer;
            public bool Available => true;
            public Task<CloudCheck> CheckAsync(MigrationJob job, MigItem item, CancellationToken ct) => Task.FromResult(Answer(item));
        }

        static void Write(string p, string text) { Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, text, Encoding.UTF8); }

        public static IEnumerable<TestCaseResult> Run(string box)
        {
            var res = new List<TestCaseResult>();
            void Check(string n, bool ok, string d) => res.Add(new TestCaseResult { Name = "Migração: " + n, Passed = ok, Detail = d });

            var root = Path.Combine(box, "migracao");
            var src = Path.Combine(root, "Documentos");
            var drive = Path.Combine(root, "MeuDrive");
            var dest = Path.Combine(drive, "Organizado", "Documentos");
            var jobs = Path.Combine(root, "tarefas");
            Directory.CreateDirectory(jobs); Directory.CreateDirectory(dest);
            Write(Path.Combine(src, "relatorio.docx"), "conteúdo do relatório " + new string('x', 5000));
            Write(Path.Combine(src, "fotos", "viagem.jpg"), "imagem " + new string('y', 8000));
            Write(Path.Combine(src, "notas.txt"), "notas pessoais");
            Write(Path.Combine(src, "agenda.sqlite"), "banco de dados ativo");
            Write(Path.Combine(src, "vm.vhdx"), "disco virtual");
            Write(Path.Combine(src, "app", "node_modules", "pacote.js"), "dependência");
            Write(Path.Combine(dest, "Documentos", "notas.txt"), "arquivo já existente no destino");
            var existingHash = Hashing.Sha256File(Path.Combine(dest, "Documentos", "notas.txt"));
            var originals = Directory.GetFiles(src, "*", SearchOption.AllDirectories).ToDictionary(f => f, f => Hashing.Sha256File(f));

                        Check("arquivos de AppData, programas e Windows nunca são migrados", MigrationEngine.BlockReason(Path.Combine(PathUtil.LocalAppData, "x", "a.docx")) != null && MigrationEngine.BlockReason(Path.Combine(PathUtil.ProgramFiles, "a.docx")) != null,
                MigrationEngine.BlockReason(Path.Combine(PathUtil.LocalAppData, "x", "a.docx")));
            Func<string, string> sandboxBlocker = p => MigrationEngine.BlockReason(p, false);
            var eng = new MigrationEngine { JobDir = jobs, SafetyMarginBytes = 0, Blocker = sandboxBlocker };
            var job = eng.Inventory(new[] { src }, dest, drive);
            Check("bancos de dados ativos, máquinas virtuais e ambientes de desenvolvimento são bloqueados",
                job.Items.Where(i => i.Rel.EndsWith("agenda.sqlite") || i.Rel.EndsWith("vm.vhdx") || i.Rel.Contains("node_modules")).All(i => i.State == MigState.Bloqueado),
                string.Join("; ", job.Items.Where(i => i.State == MigState.Bloqueado).Select(i => i.Rel + ": " + i.Note)));

            // Modo de emergência: nada é transferido.
            var emer = new MigrationEngine { JobDir = jobs, SafetyMarginBytes = 0, EmergencyMode = () => true, Blocker = sandboxBlocker };
            Check("em espaço crítico nenhuma transferência é iniciada", emer.CopyBatch(job, new FaultyTarget(drive)) == 0 && job.Items.All(i => i.State != MigState.Copiado), job.Log.LastOrDefault());

            // Falta de espaço no meio da cópia.
            var full = new FaultyTarget(drive) { FailAfterBytes = 1024 };
            eng.CopyBatch(job, full);
            var failed = job.Items.Where(i => i.State == MigState.Falhou).ToList();
            bool noPartials = !Directory.GetFiles(drive, "*" + MigrationEngine.PartialSuffix, SearchOption.AllDirectories).Any();
            Check("falta de espaço durante a cópia: falha registrada, parcial removido, original intacto",
                failed.Count >= 1 && failed[0].Note.Contains("Falta de espaço") && noPartials && originals.All(o => File.Exists(o.Key) && Hashing.Sha256File(o.Key) == o.Value),
                failed.Select(f => f.Rel + ": " + f.Note).FirstOrDefault() ?? "nenhuma falha registrada");

            // Encerramento inesperado: parcial deixado para trás e retomada.
            foreach (var f in failed) { f.State = MigState.Pendente; f.Note = null; }
            var victim = job.Items.FirstOrDefault(i => i.State == MigState.Pendente);
            if (victim == null)
            {
                Check("itens pendentes para continuar o teste", false, string.Join("; ", job.Items.Select(i => i.Rel + "=" + i.State + " (" + i.Note + ")")) + " | " + string.Join(" | ", job.Log));
                return res;
            }
            victim.Partial = victim.Dest + MigrationEngine.PartialSuffix;
            Write(victim.Partial, "parcial");
            job.Save(jobs);
            var reloaded = MigrationJob.Load(Path.Combine(jobs, job.Id + ".json"));
            eng.Resume(reloaded, new FaultyTarget(drive));
            Check("encerramento inesperado: a retomada remove só o parcial do próprio app", !File.Exists(victim.Partial) && reloaded.Items.All(i => i.Partial == null), "Estado lido do disco e retomado.");
            job = reloaded;

            // Cópia normal (com conflito).
            eng.CopyBatch(job, new FaultyTarget(drive));
            var conflict = job.Items.FirstOrDefault(i => i.Rel.EndsWith("notas.txt"));
            Check("conflito no destino: nada é sobrescrito", conflict != null && conflict.State == MigState.Conflito && Hashing.Sha256File(Path.Combine(dest, "Documentos", "notas.txt")) == existingHash, conflict?.Note);
            var copied = job.Items.Where(i => i.State == MigState.Copiado).ToList();
            Check("cópias conferidas por SHA-256 ao ler de volta", copied.Count == 2 && copied.All(i => Hashing.Sha256File(i.Dest) == originals[i.Source]), copied.Count + " arquivos copiados. " + string.Join("; ", job.Items.Select(i => i.Rel + "=" + i.State + " (" + i.Note + ")")));
            if (copied.Count < 2) return res;

            // Sem API: nada é comprovado.
            eng.VerifyCloudAsync(job, null).Wait();
            Check("sem a API do Google Drive o envio não é dado como comprovado", job.Items.All(i => i.State != MigState.Conferido), job.Log.LastOrDefault());

            // Interrupção de internet: a nuvem ainda não tem o arquivo.
            eng.VerifyCloudAsync(job, new FakeVerifier { Answer = i => new CloudCheck { Found = false, Error = "Arquivo ainda não aparece na nuvem" } }).Wait();
            Check("internet interrompida (arquivo não chegou à nuvem): original preservado", job.Items.Count(i => i.State == MigState.Copiado) == 2, job.Items.FirstOrDefault(i => i.State == MigState.Copiado)?.Note);

            // Sincronização incompleta: a nuvem não informa soma.
            eng.VerifyCloudAsync(job, new FakeVerifier { Answer = i => new CloudCheck { Found = true, Size = i.Size } }).Wait();
            Check("sincronização incompleta (sem soma de verificação): integridade não comprovada", job.Items.Count(i => i.State == MigState.NaNuvemSemHash) == 2, job.Items.FirstOrDefault(i => i.State == MigState.NaNuvemSemHash)?.Note);

            // Integridade divergente em um, conferida no outro.
            var bad = copied[0];
            eng.VerifyCloudAsync(job, new FakeVerifier { Answer = i => new CloudCheck { Found = true, Size = i.Size, Sha256 = i == bad ? new string('0', 64) : i.Sha256 } }).Wait();
            Check("integridade divergente na nuvem é detectada", bad.State == MigState.Divergente && copied[1].State == MigState.Conferido, bad.Note);

            // Backup independente.
            var backup = Path.Combine(root, "BackupExterno");
            foreach (var it in copied) { var b = Path.Combine(backup, it.Rel); Directory.CreateDirectory(Path.GetDirectoryName(b)); File.Copy(it.Source, b); }
            eng.VerifyBackup(job, backup);
            Check("cópia de segurança independente conferida por SHA-256", copied[1].State == MigState.BackupConferido && bad.State == MigState.Divergente, copied[1].Note);

            // Remoção do original exige nova autorização; original alterado não é removido.
            var r1 = eng.RecycleOriginals(job, false);
            Check("sem nova autorização, nenhum original é removido", File.Exists(copied[1].Source) && r1.Count == 1, r1[0]);
            File.AppendAllText(copied[1].Source, " alterado");
            var r2 = eng.RecycleOriginals(job, true);
            Check("original alterado depois da conferência não é removido", File.Exists(copied[1].Source) && copied[1].State == MigState.BackupConferido, r2.FirstOrDefault());
            Check("o arquivo com integridade divergente nunca é candidato à remoção", File.Exists(bad.Source), bad.Note);
            return res;
        }
    }
}
