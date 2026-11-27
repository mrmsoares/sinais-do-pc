using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SinaisDoPC.Core.Storage
{
    /// <summary>Os cinco níveis de risco definidos pela política de limpeza.</summary>
    public enum Risk
    {
        Verde,     // baixo risco: descartável e regenerável, elegível para limpeza mediante autorização
        Amarelo,   // requer análise: pode afetar configurações, desempenho ou funcionalidades
        Laranja,   // dados do usuário: organizar, transferir ou arquivar; nunca limpeza automática
        Vermelho,  // protegido: essencial ao Windows, a aplicativos ou à integridade do sistema
        Cinza,     // desconhecido: finalidade não identificada com segurança; exclusão bloqueada
    }

    public enum Category
    {
        SistemaWindows,
        MemoriaVirtual,
        Restauracao,
        AtualizacoesWindows,
        ProgramasInstalados,
        DadosDeProgramas,
        TemporariosCaches,
        LogsRelatorios,
        Jogos,
        Virtualizacao,
        Backups,
        Nuvem,
        DadosPessoais,
        Desenvolvimento,
        InteligenciaArtificial,
        Lixeira,
        Desconhecido,
    }

    public static class Names
    {
        public static string Of(Risk r) => r switch
        {
            Risk.Verde => "Verde — baixo risco",
            Risk.Amarelo => "Amarelo — requer análise",
            Risk.Laranja => "Laranja — dados do usuário",
            Risk.Vermelho => "Vermelho — protegido",
            _ => "Cinza — desconhecido",
        };

        public static string Short(Risk r) => r switch
        {
            Risk.Verde => "Baixo risco",
            Risk.Amarelo => "Requer análise",
            Risk.Laranja => "Dados do usuário",
            Risk.Vermelho => "Protegido",
            _ => "Desconhecido",
        };

        public static string Explain(Risk r) => r switch
        {
            Risk.Verde => "Comprovadamente descartável e regenerável. Elegível para a Limpeza Segura, sempre com simulação e autorização.",
            Risk.Amarelo => "A remoção pode afetar configurações, desempenho ou funções de aplicativos. Analise antes; o app não limpa automaticamente.",
            Risk.Laranja => "Seus dados. Podem ser organizados, transferidos ou arquivados, mas nunca entram na limpeza automática.",
            Risk.Vermelho => "Essencial ao Windows, a aplicativos ou à integridade do sistema. Protegido contra exclusão.",
            _ => "Finalidade não identificada com segurança. A exclusão fica bloqueada.",
        };

        public static string Of(Category c) => c switch
        {
            Category.SistemaWindows => "Windows e sistema",
            Category.MemoriaVirtual => "Paginação, hibernação e troca",
            Category.Restauracao => "Restauração do sistema",
            Category.AtualizacoesWindows => "Atualizações do Windows",
            Category.ProgramasInstalados => "Programas instalados",
            Category.DadosDeProgramas => "Dados de programas (AppData e ProgramData)",
            Category.TemporariosCaches => "Temporários e caches",
            Category.LogsRelatorios => "Logs, despejos e relatórios",
            Category.Jogos => "Jogos e bibliotecas",
            Category.Virtualizacao => "Máquinas virtuais, Docker e WSL",
            Category.Backups => "Backups locais",
            Category.Nuvem => "Sincronizado com a nuvem",
            Category.DadosPessoais => "Documentos, fotos, vídeos e downloads",
            Category.Desenvolvimento => "Desenvolvimento e dependências",
            Category.InteligenciaArtificial => "Ferramentas de IA e modelos",
            Category.Lixeira => "Lixeira",
            _ => "Não identificado",
        };
    }

    /// <summary>Uma regra de conhecimento sobre um local do disco.</summary>
    public sealed class KnownLocation
    {
        public string Id;
        /// <summary>Caminho com marcadores ({LAD}, {RAD}, {UP}...). Um segmento "*" casa com qualquer nome.</summary>
        public string Pattern;
        /// <summary>Se definido, a regra casa com qualquer pasta com este nome (ex.: node_modules).</summary>
        public string AnyFolderNamed;
        /// <summary>Se definido, a regra só vale para arquivos com este nome ou extensão (".vhdx").</summary>
        public string FileNameOrExt;
        public string Label;
        public Category Category;
        public Risk Risk;
        public string App;
        public string Purpose;
        public string Action;
        public string Evidence;
        public string CleanupRuleId;
        public bool Transferable;
        public bool Inherit = true;
        /// <summary>Área estritamente protegida: regras por nome (ex.: caches) não valem dentro dela.</summary>
        public bool Strict;
        /// <summary>Regras por nome só valem dentro destas raízes (resolvidas), se definidas.</summary>
        public string[] OnlyUnder;
    }

    public sealed class Classification
    {
        public KnownLocation Rule;
        public bool Inherited;
        public Category Category => Rule?.Category ?? Category.Desconhecido;
        public Risk Risk => Rule?.Risk ?? Risk.Cinza;
        public static readonly Classification Unknown = new Classification();
    }

    /// <summary>
    /// Classifica pastas e arquivos de uma varredura usando a base de conhecimento.
    /// A classificação de exibição nunca torna nada elegível para limpeza: a elegibilidade é
    /// decidida só pelas regras de limpeza, que revalidam cada arquivo.
    /// </summary>
    public sealed class Classifier
    {
        internal sealed class TrieNode
        {
            public readonly Dictionary<string, TrieNode> Lit = new Dictionary<string, TrieNode>(StringComparer.OrdinalIgnoreCase);
            public TrieNode Wild;
            public KnownLocation Rule;
            public List<KnownLocation> FileRules;
            public int Wilds;
        }

        /// <summary>Estado do autômato de caminhos numa pasta (usado durante a varredura).</summary>
        public sealed class State
        {
            internal TrieNode[] Nodes;
            internal static readonly State Empty = new State { Nodes = new TrieNode[0] };
        }

        readonly TrieNode _root = new TrieNode();
        readonly Dictionary<string, List<KnownLocation>> _byName = new Dictionary<string, List<KnownLocation>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, KnownLocation> _byExt = new Dictionary<string, KnownLocation>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<KnownLocation, Classification> _exact = new Dictionary<KnownLocation, Classification>();
        readonly Dictionary<KnownLocation, Classification> _inherited = new Dictionary<KnownLocation, Classification>();
        readonly object _cacheLock = new object();
        public IReadOnlyList<KnownLocation> Rules { get; }

        public Classifier(IEnumerable<KnownLocation> rules, string volumeRoot)
        {
            var list = rules.ToList();
            Rules = list;
            foreach (var r in list)
            {
                if (r.AnyFolderNamed != null)
                {
                    List<KnownLocation> l;
                    if (!_byName.TryGetValue(r.AnyFolderNamed, out l)) _byName[r.AnyFolderNamed] = l = new List<KnownLocation>();
                    if (r.OnlyUnder != null) r.OnlyUnder = r.OnlyUnder.Select(x => KnowledgeBase.Resolve(x, volumeRoot) ?? x).ToArray();
                    l.Add(r);
                    continue;
                }
                if (r.Pattern == null && r.FileNameOrExt != null && r.FileNameOrExt.StartsWith("."))
                {
                    _byExt[r.FileNameOrExt] = r;
                    continue;
                }
                var resolved = KnowledgeBase.Resolve(r.Pattern, volumeRoot);
                if (resolved == null) continue;
                var node = _root;
                foreach (var seg in resolved.TrimEnd('\\').Split('\\'))
                {
                    if (seg == "*") node = node.Wild ?? (node.Wild = new TrieNode { Wilds = node.Wilds + 1 });
                    else
                    {
                        TrieNode next;
                        if (!node.Lit.TryGetValue(seg, out next)) node.Lit[seg] = next = new TrieNode { Wilds = node.Wilds };
                        node = next;
                    }
                }
                if (r.FileNameOrExt != null) (node.FileRules ?? (node.FileRules = new List<KnownLocation>())).Add(r);
                else if (node.Rule == null) node.Rule = r; // a primeira regra declarada para um caminho prevalece
            }
        }

        Classification Exact(KnownLocation r)
        {
            lock (_cacheLock)
            {
                Classification c;
                if (!_exact.TryGetValue(r, out c)) _exact[r] = c = new Classification { Rule = r };
                return c;
            }
        }

        Classification Inherited(KnownLocation r)
        {
            lock (_cacheLock)
            {
                Classification c;
                if (!_inherited.TryGetValue(r, out c)) _inherited[r] = c = new Classification { Rule = r, Inherited = true };
                return c;
            }
        }

        static string[] Segments(string path) => PathUtil.Normalize(path).TrimEnd('\\').Split('\\');

        static State Step(State s, string seg)
        {
            if (s.Nodes.Length == 0) return State.Empty;
            List<TrieNode> next = null;
            foreach (var n in s.Nodes)
            {
                TrieNode m;
                if (n.Lit.TryGetValue(seg, out m)) (next ?? (next = new List<TrieNode>(2))).Add(m);
                if (n.Wild != null) (next ?? (next = new List<TrieNode>(2))).Add(n.Wild);
            }
            return next == null ? State.Empty : new State { Nodes = next.ToArray() };
        }

        /// <summary>Regra que termina exatamente aqui; entre várias, vence a que usou menos curingas.</summary>
        static KnownLocation Terminal(State s)
        {
            TrieNode best = null;
            foreach (var n in s.Nodes)
                if (n.Rule != null && (best == null || n.Wilds < best.Wilds)) best = n;
            return best?.Rule;
        }

        KnownLocation ByName(string name, Func<string> fullPath)
        {
            List<KnownLocation> l;
            if (!_byName.TryGetValue(name, out l)) return null;
            string p = null;
            foreach (var r in l)
            {
                if (r.OnlyUnder == null) return r;
                p = p ?? fullPath();
                if (r.OnlyUnder.Any(u => PathUtil.IsUnder(p, u))) return r;
            }
            return null;
        }

        Classification Decide(State st, Classification parent, string name, Func<string> fullPath)
        {
            var exact = Terminal(st);
            if (exact != null) return Exact(exact);
            if (parent?.Rule != null && parent.Rule.Strict) return Inherited(parent.Rule);
            var named = ByName(name, fullPath);
            if (named != null) return Exact(named);
            if (parent?.Rule != null && parent.Rule.Inherit) return Inherited(parent.Rule);
            return Classification.Unknown;
        }

        /// <summary>Estado e classificação de uma pasta qualquer, percorrendo o caminho desde a raiz.</summary>
        public State Start(string path, out Classification cls)
        {
            var st = new State { Nodes = new[] { _root } };
            cls = Classification.Unknown;
            string acc = null;
            foreach (var seg in Segments(path))
            {
                acc = acc == null ? seg : acc + "\\" + seg;
                st = Step(st, seg);
                var a = acc;
                cls = Decide(st, cls, seg, () => a);
            }
            return st;
        }

        /// <summary>Avança para uma subpasta.</summary>
        public State Child(State parentState, Classification parentClass, string name, Func<string> fullPath, out Classification cls)
        {
            var st = Step(parentState ?? State.Empty, name);
            cls = Decide(st, parentClass, name, fullPath);
            return st;
        }

        /// <summary>Classificação de um arquivo (regras de nome de arquivo e de extensão; senão, a da pasta).</summary>
        public Classification ForFile(State dirState, Classification dirClass, string fileName)
        {
            if (dirState != null)
                foreach (var n in dirState.Nodes)
                    if (n.FileRules != null)
                        foreach (var r in n.FileRules)
                            if (r.FileNameOrExt.Equals(fileName, StringComparison.OrdinalIgnoreCase)) return Exact(r);
            if (dirClass?.Rule == null || !dirClass.Rule.Strict)
            {
                KnownLocation e;
                if (_byExt.Count > 0 && _byExt.TryGetValue(PathUtil.Ext(fileName), out e)) return Exact(e);
            }
            return dirClass ?? Classification.Unknown;
        }

        public Classification ClassifyPath(string path) { Classification c; Start(path, out c); return c; }

        /// <summary>Classificação de uma pasta reconhecida como projeto de software.</summary>
        public Classification ProjectClass(KnownLocation projectRule) => Exact(projectRule);

        public Classification ClassifyFile(string fullPath)
        {
            var dir = System.IO.Path.GetDirectoryName(fullPath);
            Classification dc;
            var st = Start(dir, out dc);
            return ForFile(st, dc, System.IO.Path.GetFileName(fullPath));
        }
    }
}