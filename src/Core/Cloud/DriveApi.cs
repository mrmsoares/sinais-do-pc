using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SinaisDoPC.Core.Settings;

namespace SinaisDoPC.Core.Cloud
{
    public sealed class DriveQuota
    {
        public long? Limit;      // null = ilimitado
        public long Usage, UsageInDrive, UsageInTrash;
    }

    public sealed class CloudCheck
    {
        public bool Found;
        public long Size;
        public string Sha256, Md5;
        public string Error;
    }

    /// <summary>
    /// Cliente opcional da API oficial do Google Drive (v3), só com o escopo de LEITURA DE METADADOS
    /// (drive.metadata.readonly): lê a cota da conta e as somas de verificação dos arquivos enviados,
    /// sem acesso ao conteúdo. Requer um ID de cliente OAuth do tipo "App para computador" criado pelo
    /// próprio usuário no Google Cloud. O token de atualização é guardado com a DPAPI do Windows.
    /// </summary>
    public sealed class DriveApi
    {
        const string Scope = "https://www.googleapis.com/auth/drive.metadata.readonly";
        const string AuthUrl = "https://accounts.google.com/o/oauth2/v2/auth";
        const string TokenUrl = "https://oauth2.googleapis.com/token";
        const string Api = "https://www.googleapis.com/drive/v3/";
        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        readonly AppSettings _s;
        string _access;
        DateTime _accessExpires;

        public DriveApi(AppSettings s) { _s = s; }

        public bool Configured => !string.IsNullOrWhiteSpace(_s.DriveClientId) && SecretStore.Has("google.refresh");
        public bool HasClient => !string.IsNullOrWhiteSpace(_s.DriveClientId) && SecretStore.Has("google.secret");

        public static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        /// <summary>Autorização no navegador (fluxo para apps instalados com PKCE e retorno em 127.0.0.1).</summary>
        public async Task ConnectAsync(string clientId, string clientSecret, CancellationToken ct)
        {
            var verifierBytes = new byte[48]; using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(verifierBytes);
            var verifier = B64Url(verifierBytes);
            string challenge; using (var sha = SHA256.Create()) challenge = B64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
            var stateBytes = new byte[16]; using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(stateBytes);
            var state = B64Url(stateBytes);

            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var redirect = "http://127.0.0.1:" + port;
            var url = AuthUrl + "?client_id=" + Uri.EscapeDataString(clientId) + "&redirect_uri=" + Uri.EscapeDataString(redirect)
                + "&response_type=code&scope=" + Uri.EscapeDataString(Scope) + "&code_challenge=" + challenge + "&code_challenge_method=S256"
                + "&state=" + state + "&access_type=offline&prompt=consent";
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            string code = null, error = null;
            try
            {
                using (ct.Register(() => listener.Stop()))
                using (var client = await listener.AcceptTcpClientAsync())
                using (var stream = client.GetStream())
                {
                    var buf = new byte[8192];
                    int n = await stream.ReadAsync(buf, 0, buf.Length, ct);
                    var req = Encoding.ASCII.GetString(buf, 0, n);
                    var line = req.Split('\n')[0];
                    var q = line.Split(' ').Length > 1 ? line.Split(' ')[1] : "";
                    var qs = ParseQuery(q.Contains("?") ? q.Substring(q.IndexOf('?') + 1) : "");
                    string st; qs.TryGetValue("state", out st);
                    qs.TryGetValue("code", out code); qs.TryGetValue("error", out error);
                    if (st != state) { code = null; error = "estado inválido"; }
                    var html = "<html><head><meta charset='utf-8'><title>Sinais do PC</title></head><body style='font-family:Segoe UI;background:#0A0E15;color:#E7ECF4;padding:40px'><h2>"
                        + (code != null ? "Conexão autorizada." : "Conexão não autorizada.") + "</h2><p>Você pode fechar esta janela e voltar ao Sinais do PC.</p></body></html>";
                    var body = Encoding.UTF8.GetBytes(html);
                    var head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(head, 0, head.Length, ct);
                    await stream.WriteAsync(body, 0, body.Length, ct);
                }
            }
            finally { listener.Stop(); }
            if (code == null) throw new InvalidOperationException("O Google não autorizou a conexão" + (error != null ? ": " + error : "."));

            var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["code"] = code, ["client_id"] = clientId, ["client_secret"] = clientSecret, ["redirect_uri"] = redirect,
                ["grant_type"] = "authorization_code", ["code_verifier"] = verifier,
            });
            var resp = await Http.PostAsync(TokenUrl, form, ct);
            var json = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode) throw new InvalidOperationException("Falha ao obter o token: " + ErrorOf(json));
            var d = Json.ParseObject(json);
            var refresh = d.Str("refresh_token");
            if (string.IsNullOrEmpty(refresh)) throw new InvalidOperationException("O Google não devolveu um token de atualização.");
            _s.DriveClientId = clientId; _s.Save();
            SecretStore.Set("google.secret", clientSecret);
            SecretStore.Set("google.refresh", refresh);
            _access = d.Str("access_token");
            _accessExpires = DateTime.UtcNow.AddSeconds(d.Num("expires_in", 3000) - 60);
        }

        public void Disconnect()
        {
            SecretStore.Set("google.refresh", null);
            _access = null;
        }

        static Dictionary<string, string> ParseQuery(string q)
        {
            var d = new Dictionary<string, string>();
            foreach (var part in q.Split('&'))
            {
                var i = part.IndexOf('=');
                if (i <= 0) continue;
                d[Uri.UnescapeDataString(part.Substring(0, i))] = Uri.UnescapeDataString(part.Substring(i + 1).Replace('+', ' '));
            }
            return d;
        }

        static string ErrorOf(string json)
        {
            try { var d = Json.ParseObject(json); return d.Str("error_description") ?? d.Obj("error")?.Str("message") ?? d.Str("error") ?? json; }
            catch { return json.Length > 200 ? json.Substring(0, 200) : json; }
        }

        async Task<string> AccessToken(CancellationToken ct)
        {
            if (_access != null && DateTime.UtcNow < _accessExpires) return _access;
            var refresh = SecretStore.Get("google.refresh");
            var secret = SecretStore.Get("google.secret");
            if (refresh == null || secret == null) throw new InvalidOperationException("A API do Google Drive não está conectada.");
            var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["client_id"] = _s.DriveClientId, ["client_secret"] = secret, ["refresh_token"] = refresh, ["grant_type"] = "refresh_token" });
            var resp = await Http.PostAsync(TokenUrl, form, ct);
            var json = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode) throw new InvalidOperationException("Falha ao renovar o acesso: " + ErrorOf(json));
            var d = Json.ParseObject(json);
            _access = d.Str("access_token");
            _accessExpires = DateTime.UtcNow.AddSeconds(d.Num("expires_in", 3000) - 60);
            return _access;
        }

        async Task<Dictionary<string, object>> Get(string path, CancellationToken ct)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, Api + path);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await AccessToken(ct));
            var resp = await Http.SendAsync(req, ct);
            var json = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode) throw new InvalidOperationException("API do Google Drive: " + (int)resp.StatusCode + " " + ErrorOf(json));
            return Json.ParseObject(json);
        }

        public async Task<DriveQuota> QuotaAsync(CancellationToken ct = default)
        {
            var d = (await Get("about?fields=storageQuota", ct)).Obj("storageQuota");
            var q = new DriveQuota { Usage = (long)d.Num("usage"), UsageInDrive = (long)d.Num("usageInDrive"), UsageInTrash = (long)d.Num("usageInDriveTrash") };
            if (d.Str("limit") != null) q.Limit = (long)d.Num("limit");
            return q;
        }

        static string Q(string s) => s.Replace("\\", "\\\\").Replace("'", "\\'");

        /// <summary>
        /// Localiza na nuvem o arquivo correspondente a um caminho relativo ao Meu Drive e devolve tamanho e
        /// somas de verificação calculadas pelo Google. Se houver mais de um com o mesmo nome, nada é afirmado.
        /// </summary>
        public async Task<CloudCheck> CheckAsync(IList<string> segmentsUnderMyDrive, CancellationToken ct = default)
        {
            string parent = "root";
            for (int i = 0; i < segmentsUnderMyDrive.Count; i++)
            {
                bool last = i == segmentsUnderMyDrive.Count - 1;
                var q = "name = '" + Q(segmentsUnderMyDrive[i]) + "' and '" + parent + "' in parents and trashed = false" + (last ? "" : " and mimeType = 'application/vnd.google-apps.folder'");
                var d = await Get("files?q=" + Uri.EscapeDataString(q) + "&fields=" + Uri.EscapeDataString("files(id,name,size,md5Checksum,sha256Checksum,mimeType)") + "&pageSize=10&spaces=drive", ct);
                var files = d.Arr("files") ?? new List<object>();
                if (files.Count == 0) return new CloudCheck { Found = false, Error = last ? "Arquivo ainda não aparece na nuvem" : "Pasta ainda não aparece na nuvem: " + segmentsUnderMyDrive[i] };
                if (files.Count > 1) return new CloudCheck { Found = false, Error = "Há mais de um item com o nome \"" + segmentsUnderMyDrive[i] + "\"; a conferência não é conclusiva" };
                var f = files[0] as Dictionary<string, object>;
                if (!last) { parent = f.Str("id"); continue; }
                return new CloudCheck { Found = true, Size = (long)f.Num("size", -1), Sha256 = f.Str("sha256Checksum"), Md5 = f.Str("md5Checksum") };
            }
            return new CloudCheck { Found = false, Error = "Caminho vazio" };
        }
    }
}
