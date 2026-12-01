using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>
    /// Frontier account login (OAuth2 with PKCE) and the Companion API (CAPI): profile, docked market, fleet carrier.
    /// Needs a Client ID from Frontier's developer zone (user.frontierstore.net/developer) with the redirect URI shown in
    /// the app. Tokens are kept in %APPDATA%\ED Toolbox\frontier.json.
    /// </summary>
    public class FrontierApi
    {
        public static readonly FrontierApi Instance = new FrontierApi();
        public const string AuthServer = "https://auth.frontierstore.net";
        public const string Capi = "https://companion.orerve.net";
        public const int Port = 47821;
        public static string RedirectUri => $"http://localhost:{Port}/auth";

        public class Tokens
        {
            public string ClientId;
            public string AccessToken, RefreshToken, TokenType = "Bearer";
            public DateTime Expires;
            public DateTime Authorized;
            public string Commander;
        }

        private static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        private Tokens tokens = Read();
        public event Action Changed;
        public string Status { get; private set; } = "";
        public JObject Profile { get; private set; }
        public JObject Carrier { get; private set; }
        public JObject Market { get; private set; }
        public DateTime? Fetched { get; private set; }

        public string ClientId
        {
            get => tokens.ClientId ?? "";
            set
            {
                tokens.ClientId = (value ?? "").Trim();
                Write();
            }
        }

        public bool Connected => !string.IsNullOrEmpty(tokens.RefreshToken) && DateTime.UtcNow - tokens.Authorized < TimeSpan.FromDays(25);
        public string Commander => tokens.Commander;
        public DateTime? AuthorizedAt => string.IsNullOrEmpty(tokens.RefreshToken) ? (DateTime?)null : tokens.Authorized;

        private static string FilePath => Path.Combine(BuildStore.Folder, "frontier.json");

        private static Tokens Read()
        {
            try
            {
                return File.Exists(FilePath) ? JsonConvert.DeserializeObject<Tokens>(File.ReadAllText(FilePath)) ?? new Tokens() : new Tokens();
            }
            catch
            {
                return new Tokens();
            }
        }

        private void Write()
        {
            try
            {
                File.WriteAllText(FilePath, JsonConvert.SerializeObject(tokens, Formatting.Indented));
            }
            catch
            {
                // read-only folder
            }
        }

        private void Set(string status)
        {
            Status = status;
            Changed?.Invoke();
        }

        public void Disconnect()
        {
            tokens = new Tokens { ClientId = tokens.ClientId };
            Profile = Carrier = Market = null;
            Write();
            Set("Disconnected.");
        }

        // ------------------------------------------------------------------ login

        private string verifier, state;
        private HttpListener listener;

        private static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        /// <summary>The address to open in the browser. Also starts a local listener that catches the redirect.</summary>
        public string BeginLogin()
        {
            if (string.IsNullOrEmpty(ClientId)) throw new InvalidOperationException("Enter your Client ID first.");
            var bytes = new byte[32];
            RandomNumberGenerator.Fill(bytes);
            verifier = B64Url(bytes);
            using (var sha = SHA256.Create()) state = B64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier + DateTime.UtcNow.Ticks)));
            string challenge;
            using (var sha = SHA256.Create()) challenge = B64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
            StartListener();
            Set("Waiting for you to log in to Frontier in your browser…");
            return $"{AuthServer}/auth?audience=frontier&scope=auth%20capi&response_type=code&client_id={Uri.EscapeDataString(ClientId)}" +
                   $"&code_challenge={challenge}&code_challenge_method=S256&state={state}&redirect_uri={Uri.EscapeDataString(RedirectUri)}";
        }

        private void StartListener()
        {
            try
            {
                listener?.Close();
                listener = new HttpListener();
                listener.Prefixes.Add($"http://localhost:{Port}/");
                listener.Start();
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var ctx = await listener.GetContextAsync();
                        var html = "<html><body style='font-family:sans-serif;background:#111;color:#eee;padding:40px'><h2>ED Toolbox</h2><p>Frontier login received. You can close this tab.</p></body></html>";
                        var buf = Encoding.UTF8.GetBytes(html);
                        ctx.Response.ContentType = "text/html";
                        ctx.Response.OutputStream.Write(buf, 0, buf.Length);
                        ctx.Response.Close();
                        await CompleteLogin(ctx.Request.Url.ToString());
                    }
                    catch (Exception ex)
                    {
                        if (listener != null) Set("Login listener stopped: " + ex.GetBaseException().Message);
                    }
                    finally
                    {
                        try { listener?.Close(); } catch { }
                        listener = null;
                    }
                });
            }
            catch (Exception ex)
            {
                listener = null;
                Set("Couldn't listen on localhost (" + ex.GetBaseException().Message + "). After logging in, paste the address the browser ends on.");
            }
        }

        /// <summary>Finishes the login from the redirect address (caught by the listener or pasted by you).</summary>
        public async Task<bool> CompleteLogin(string redirectedUrl)
        {
            try
            {
                var q = (redirectedUrl ?? "").Split('?').Skip(1).FirstOrDefault() ?? "";
                var args = q.Split('&').Select(p => p.Split('=')).Where(p => p.Length == 2).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
                if (args.TryGetValue("error", out var err)) return Fail("Frontier refused: " + err + (args.TryGetValue("error_description", out var d) ? " (" + d + ")" : ""));
                if (!args.TryGetValue("code", out var code)) return Fail("No login code in that address.");
                if (state != null && args.TryGetValue("state", out var st) && st != state) return Fail("The login answer doesn't match this request. Try again.");
                var form = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code", ["client_id"] = ClientId, ["code_verifier"] = verifier ?? "", ["code"] = code, ["redirect_uri"] = RedirectUri
                });
                var res = await http.PostAsync(AuthServer + "/token", form);
                var body = await res.Content.ReadAsStringAsync();
                if (!res.IsSuccessStatusCode) return Fail($"Token exchange failed ({(int)res.StatusCode}): {Short(body)}");
                Take(JObject.Parse(body));
                tokens.Authorized = DateTime.UtcNow;
                Write();
                Set("Connected to Frontier.");
                await FetchAllAsync();
                return true;
            }
            catch (Exception ex)
            {
                return Fail(ex.GetBaseException().Message);
            }
        }

        private bool Fail(string message)
        {
            Set(message);
            return false;
        }

        private static string Short(string s) => s == null ? "" : s.Length > 200 ? s.Substring(0, 200) + "…" : s;

        private void Take(JObject t)
        {
            tokens.AccessToken = (string)t["access_token"];
            tokens.RefreshToken = (string)t["refresh_token"] ?? tokens.RefreshToken;
            tokens.TokenType = (string)t["token_type"] ?? "Bearer";
            tokens.Expires = DateTime.UtcNow.AddSeconds(((int?)t["expires_in"] ?? 14400) - 60);
        }

        private async Task<bool> EnsureToken()
        {
            if (!string.IsNullOrEmpty(tokens.AccessToken) && DateTime.UtcNow < tokens.Expires) return true;
            if (string.IsNullOrEmpty(tokens.RefreshToken)) return false;
            var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["client_id"] = ClientId, ["refresh_token"] = tokens.RefreshToken });
            var res = await http.PostAsync(AuthServer + "/token", form);
            if (!res.IsSuccessStatusCode)
            {
                tokens.AccessToken = tokens.RefreshToken = null;
                Write();
                Set("Your Frontier login expired: connect again.");
                return false;
            }

            Take(JObject.Parse(await res.Content.ReadAsStringAsync()));
            Write();
            return true;
        }

        // ------------------------------------------------------------------ CAPI

        private async Task<JObject> Get(string path, CancellationToken token = default)
        {
            if (!await EnsureToken()) return null;
            using var req = new HttpRequestMessage(HttpMethod.Get, Capi + path);
            req.Headers.TryAddWithoutValidation("Authorization", $"{tokens.TokenType} {tokens.AccessToken}");
            req.Headers.UserAgent.ParseAdd("ED-Toolbox/2");
            using var res = await http.SendAsync(req, token);
            if ((int)res.StatusCode == 422 || res.StatusCode == HttpStatusCode.Unauthorized)
            {
                tokens.AccessToken = null;
                if (!await EnsureToken()) return null;
                return await Get(path, token);
            }

            if (res.StatusCode == HttpStatusCode.NoContent || !res.IsSuccessStatusCode) return null;
            var text = await res.Content.ReadAsStringAsync();
            return string.IsNullOrWhiteSpace(text) ? null : JObject.Parse(text);
        }

        public async Task FetchAllAsync()
        {
            try
            {
                Set("Reading your Frontier data…");
                Profile = await Get("/profile");
                tokens.Commander = (string)Profile?["commander"]?["name"] ?? tokens.Commander;
                Market = (bool?)Profile?["commander"]?["docked"] == true ? await Get("/market") : null;
                Carrier = await Get("/fleetcarrier");
                Fetched = DateTime.Now;
                Write();
                Set(Profile == null ? "Connected, but Frontier returned no profile (the servers may be busy, or the game isn't set up on this account)." : $"Updated {DateTime.Now:HH:mm}.");
            }
            catch (Exception ex)
            {
                Set("Couldn't read Frontier data: " + ex.GetBaseException().Message);
            }
        }

        /// <summary>Your fleet carrier's cargo from CAPI, commodity name → tons.</summary>
        public Dictionary<string, int> CarrierCargo()
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in Carrier?["cargo"] as JArray ?? new JArray())
            {
                var name = (string)c["locName"] ?? (string)c["commodity"];
                if (string.IsNullOrEmpty(name)) continue;
                d[name] = (d.TryGetValue(name, out var v) ? v : 0) + ((int?)c["qty"] ?? 0);
            }

            return d;
        }
    }
}
