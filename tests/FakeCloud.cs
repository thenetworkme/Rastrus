using System.Net;
using System.Text;
using System.Text.Json.Nodes;

/// <summary>Supabase en memoria, con lo justo que usa Rastro: una sola cuenta, código 123456 y tokens de renovación de un solo uso.</summary>
sealed class FakeCloud : HttpMessageHandler
{
    public readonly Dictionary<string, SortedDictionary<string, JsonObject>> Tables = [];
    public readonly Dictionary<string, byte[]> Photos = [];
    public readonly List<string> Log = [];
    public string User = "11111111-1111-1111-1111-111111111111";
    public string Email = "a@b.co", Challenge = "";
    public bool Offline, GitHub = true;

    /// <summary>Hace de navegador: el usuario acepta y vuelve a Rastro con lo que diga answer.</summary>
    public Action<string> Browser(string answer = "code=123456") => url =>
    {
        var q = new Uri(url).Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        Challenge = q["code_challenge"];
        _ = Task.Run(async () =>
        {
            using var http = new HttpClient();
            await http.GetAsync(new Uri(new Uri(q["redirect_to"]), "/favicon.ico?code=intruso")); // otra ruta no cuenta
            Page = await http.GetStringAsync(q["redirect_to"] + "?" + answer);
        });
    };
    public string Page = "";
    /// <summary>Guarda las filas pero la respuesta no llega.</summary>
    public bool LoseAnswer;
    long rev;
    int token;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage q, CancellationToken c) => Task.FromResult(Send(q, c));

    protected override HttpResponseMessage Send(HttpRequestMessage q, CancellationToken c)
    {
        if (Offline) throw new HttpRequestException("sin red");
        string path = q.RequestUri!.AbsolutePath.TrimStart('/'), query = Uri.UnescapeDataString(q.RequestUri.Query);
        byte[] raw = [];
        if (q.Content != null) { using var ms = new MemoryStream(); q.Content.CopyTo(ms, null, c); raw = ms.ToArray(); }
        string body = Encoding.UTF8.GetString(raw);
        Log.Add($"{q.Method} {path}");
        static HttpResponseMessage Reply(int code, string json = "") => new((HttpStatusCode)code) { Content = new StringContent(json) };

        if (path == "auth/v1/settings") return Reply(200, $$"""{"external":{"github":{{(GitHub ? "true" : "false")}}} }""");
        bool pkce = query.Contains("grant_type=pkce");
        if (pkce && (JsonNode.Parse(body)!["auth_code"]!.ToString() != "123456" || Challenge != Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(JsonNode.Parse(body)!["code_verifier"]!.ToString()))).TrimEnd('=').Replace('+', '-').Replace('/', '_'))) return Reply(400, """{"error_code":"bad_code_verifier"}""");
        if (path == "auth/v1/token" && !pkce && JsonNode.Parse(body)!["refresh_token"]!.ToString() is var old && !live.Remove(old)) return Reply(400, """{"error_code":"refresh_token_not_found"}""");
        if (path == "auth/v1/token")
        {
            live.Add($"r{++token}");
            return Reply(200, $$"""{"access_token":"a","refresh_token":"r{{token}}","expires_in":3600,"user":{"id":"{{User}}","email":"{{Email}}","user_metadata":{"user_name":"ana"} } }""");
        }
        if (q.Headers.Authorization?.Parameter != "a") return Reply(401, "{}");
        if (path == "auth/v1/logout") { if (query.Contains("scope=global")) live.Clear(); return Reply(204); }
        if (path == "rest/v1/rpc/delete_account") { Tables.Clear(); live.Clear(); return Reply(204); }
        if (path.StartsWith("rest/v1/"))
        {
            if (!Tables.TryGetValue(path[8..], out var rows)) Tables[path[8..]] = rows = [];
            if (q.Method == HttpMethod.Get)
            {
                long after = long.Parse(query.Split("rev=gt.")[1].Split('&')[0]);
                return Reply(200, new JsonArray([.. rows.Values.Where(r => (long)r["rev"]! > after).OrderBy(r => (long)r["rev"]!).Take(2).Select(r => r.DeepClone())]).ToJsonString()); // páginas de 2
            }
            foreach (var row in JsonNode.Parse(body)!.AsArray())
            {
                var o = row!.DeepClone().AsObject();
                if (path.EndsWith("/post") && o["image"]!.ToString() is { Length: not (0 or 32) }) return Reply(400, """{"code":"23514"}"""); // la tabla solo admite una
                o["rev"] = ++rev;
                rows[o["id"]!.ToString()] = o;
            }
            if (LoseAnswer) throw new HttpRequestException("respuesta perdida");
            return Reply(201);
        }
        if (path == "storage/v1/object/list/fotos") return Reply(200, new JsonArray([.. Photos.Keys.Select(k => new JsonObject { ["name"] = k.Split('/')[1] })]).ToJsonString());
        if (q.Method == HttpMethod.Delete)
        {
            var gone = JsonNode.Parse(body)!["prefixes"]!.AsArray().Select(n => n!.ToString()).Where(Photos.Remove).ToList();
            return Reply(200, new JsonArray([.. gone.Select(g => new JsonObject { ["name"] = g })]).ToJsonString());
        }
        string name = path.Split("fotos/")[1];
        if (q.Method == HttpMethod.Post) return Photos.TryAdd(name, raw) ? Reply(200, "{}") : Reply(400, """{"statusCode":"409","error":"Duplicate"}""");
        return Photos.TryGetValue(name, out var jpeg) ? new(HttpStatusCode.OK) { Content = new ByteArrayContent(jpeg) } : Reply(400, """{"statusCode":"404","error":"not_found"}""");
    }

    readonly HashSet<string> live = [];
}
