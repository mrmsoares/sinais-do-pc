using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SinaisDoPC.Core.Settings;
using SinaisDoPC.Core.Storage;

namespace SinaisDoPC.Core.Assistant
{
    public sealed class ChatMessage { public string Role; public string Text; }

    /// <summary>
    /// Assistente de IA (API oficial do Claude). Recebe apenas um resumo em texto montado pelo aplicativo
    /// e devolve apenas texto. A requisição não declara ferramentas: o modelo não tem como executar
    /// comandos, apagar arquivos, fechar programas ou mudar configurações. Nada do que ele responde é
    /// interpretado como ação. A chave de API é guardada com a DPAPI do Windows.
    /// </summary>
    public sealed class ClaudeAssistant
    {
        public const string Endpoint = "https://api.anthropic.com/v1/messages";
        /// <summary>Versão da API usada pelo formato de requisição deste aplicativo (ver documentação técnica).</summary>
        public const string ApiVersion = "2023-06-01";
        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
        readonly AppSettings _s;
        public ClaudeAssistant(AppSettings s) { _s = s; }

        public static readonly string[] QuickQuestions =
        {
            "O que está pesando?",
            "Para onde foi meu espaço?",
            "Por que meu disco está enchendo?",
            "Quais programas estão consumindo mais armazenamento?",
            "O que posso limpar com menor risco?",
            "Quais arquivos posso transferir para a nuvem?",
            "Existe algum consumo anormal no meu computador?",
        };

        public bool HasKey => SecretStore.Has("anthropic.key");
        public void SetKey(string key) => SecretStore.Set("anthropic.key", string.IsNullOrWhiteSpace(key) ? null : key.Trim());

        const string SystemPrompt =
@"Você é o assistente do Sinais do PC, um aplicativo de monitoramento e diagnóstico de armazenamento para Windows.
Responda sempre em português do Brasil, de forma clara, curta e acessível, usando os números do bloco DADOS.
Regras obrigatórias:
1. Use apenas os dados fornecidos. Não invente números, pastas, programas ou causas.
2. Separe a resposta em três partes com estes títulos: ""Fatos comprovados"" (o que os dados medidos mostram), ""Hipóteses"" (interpretações prováveis, marcadas como hipótese) e ""O que não se sabe"" (o que os dados não permitem afirmar e como confirmar no aplicativo).
3. Você não executa nada. Não diga que apagou, moveu, fechou ou alterou algo. Para liberar espaço, indique o módulo Limpeza segura do aplicativo, que simula e pede autorização, ou as ferramentas oficiais do Windows e de cada programa indicadas nos dados.
4. Nunca recomende apagar documentos, fotos, vídeos, projetos, repositórios, bancos de dados, backups, históricos de conversas, configurações ou saves de jogos. Esses itens podem ser organizados ou transferidos, nunca limpos automaticamente.
5. Atividade de gravação de um processo não prova que ele ocupou espaço. Só atribua crescimento a um programa quando os dados de crescimento por pasta mostrarem isso.
6. Itens marcados como inferidos não são comprovados: diga isso.
7. Caminhos com marcadores como %USERPROFILE% ou <pasta pessoal> foram anonimizados de propósito; não tente reconstruí-los.";

        public async Task<string> AskAsync(List<ChatMessage> history, string context, CancellationToken ct)
        {
            var key = SecretStore.Get("anthropic.key");
            if (string.IsNullOrEmpty(key)) throw new InvalidOperationException("Configure a chave da API do Claude em Configurações e segurança.");
            var messages = new List<object>();
            bool first = true;
            foreach (var m in history)
            {
                var text = m.Text;
                if (first && m.Role == "user") { text = "DADOS coletados pelo Sinais do PC neste computador:\n" + context + "\n\nPERGUNTA: " + text; first = false; }
                messages.Add(new Dictionary<string, object> { ["role"] = m.Role, ["content"] = text });
            }
            var body = new Dictionary<string, object>
            {
                ["model"] = string.IsNullOrWhiteSpace(_s.AiModel) ? "claude-opus-5-5" : _s.AiModel,
                ["max_tokens"] = 1800,
                ["system"] = SystemPrompt,
                ["messages"] = messages,
            };
            var req = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = new StringContent(Json.Serialize(body), Encoding.UTF8, "application/json") };
            req.Headers.Add("x-api-key", key);
            req.Headers.Add("anthropic-version", ApiVersion);
            var resp = await Http.SendAsync(req, ct);
            var json = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
            {
                string msg = json;
                try { msg = Json.ParseObject(json).Obj("error")?.Str("message") ?? json; } catch { }
                throw new InvalidOperationException("A API do Claude respondeu " + (int)resp.StatusCode + ": " + msg);
            }
            var d = Json.ParseObject(json);
            var sb = new StringBuilder();
            foreach (var c in d.Arr("content") ?? new List<object>())
            {
                var block = c as Dictionary<string, object>;
                if (block.Str("type") == "text") sb.Append(block.Str("text"));
            }
            return sb.ToString().Trim();
        }
    }

    /// <summary>
    /// Monta o resumo enviado ao assistente. Sem autorização específica, caminhos pessoais são
    /// anonimizados e nomes de arquivos pessoais são trocados pela extensão. Nenhum conteúdo de arquivo é enviado.
    /// </summary>
    public sealed class ContextBuilder
    {
        readonly bool _fullPaths;
        public ContextBuilder(bool allowFullPaths) { _fullPaths = allowFullPaths; }
        readonly StringBuilder _sb = new StringBuilder();

        public string P(string path, Classification cls = null)
        {
            if (_fullPaths || string.IsNullOrEmpty(path)) return path;
            var a = PathUtil.Anonymize(path);
            var cat = cls?.Category ?? Category.Desconhecido;
            bool personal = cat == Category.DadosPessoais || cat == Category.Desconhecido || cat == Category.Nuvem || cls?.Rule?.Id == KnowledgeBase.ProjectRule.Id || cat == Category.Backups;
            if (!personal) return a;
            var parts = a.Split('\\');
            if (parts.Length <= 3) return a;
            var ext = System.IO.Path.GetExtension(parts[parts.Length - 1]);
            return string.Join("\\", parts.Take(2)) + "\\<pasta pessoal>\\" + (string.IsNullOrEmpty(ext) ? "<item>" : "<arquivo " + ext + ">");
        }

        public ContextBuilder Line(string s) { _sb.AppendLine(s); return this; }
        public ContextBuilder Section(string title) { _sb.AppendLine().AppendLine("## " + title); return this; }
        public override string ToString() => _sb.ToString();
    }
}
